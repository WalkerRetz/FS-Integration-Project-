using MyBlazorApp.Models;
using MyBlazorApp.Models.Api;
using MyBlazorApp.Algorithms;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Collections.Generic;
using System.Text.Json;
using System;

namespace MyBlazorApp.Services
{
    public class EventDataService
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        private readonly List<Event> _cachedEvents;
        private AvlTree<int, Event> _eventIndex = new();
        private readonly object _syncRoot = new();
        private readonly ILogger<EventDataService> _logger;
        private readonly HttpClient _httpClient;

        public EventDataService(HttpClient httpClient, ILogger<EventDataService> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
            _cachedEvents = CreateSampleEvents();

            foreach (var ev in _cachedEvents)
            {
                _eventIndex.InsertOrUpdate(ev.Id, ev);
            }

            _logger.LogDebug("Initialized EventDataService with {Count} events indexed in AVL tree.", _cachedEvents.Count);
        }

        public async ValueTask<List<Event>> GetEventsAsync()
        {
            try
            {
                using var response = await _httpClient.GetAsync("api/events");
                if (response.IsSuccessStatusCode)
                {
                    var payload = await response.Content.ReadAsStringAsync();
                    var envelope = JsonSerializer.Deserialize<ApiEnvelope<List<EventDto>>>(payload, JsonOptions);
                    var envelopeEvents = envelope?.Data?.Select(ToDomain).ToList();
                    if (envelopeEvents != null)
                    {
                        lock (_syncRoot)
                        {
                            ApplyEventsSnapshot(envelopeEvents);
                            return MergeSorter.Sort(_cachedEvents, (a, b) => a.Date.CompareTo(b.Date));
                        }
                    }

                    var dtoEvents = JsonSerializer.Deserialize<List<EventDto>>(payload, JsonOptions);
                    if (dtoEvents != null)
                    {
                        lock (_syncRoot)
                        {
                            ApplyEventsSnapshot(dtoEvents.Select(ToDomain).ToList());
                            return MergeSorter.Sort(_cachedEvents, (a, b) => a.Date.CompareTo(b.Date));
                        }
                    }

                    var remoteEvents = JsonSerializer.Deserialize<List<Event>>(payload, JsonOptions);
                    if (remoteEvents != null)
                    {
                        lock (_syncRoot)
                        {
                            ApplyEventsSnapshot(remoteEvents);
                            return MergeSorter.Sort(_cachedEvents, (a, b) => a.Date.CompareTo(b.Date));
                        }
                    }
                }

                if (response.StatusCode != HttpStatusCode.NotFound)
                {
                    _logger.LogWarning("Remote events endpoint returned HTTP {StatusCode}; using local cache fallback.", (int)response.StatusCode);
                }

                lock (_syncRoot)
                {
                    // Merge sort guarantees O(n log n) ordering before retrieval.
                    return MergeSorter.Sort(_cachedEvents, (a, b) => a.Date.CompareTo(b.Date));
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Remote event retrieval failed; using local cache fallback.");
                lock (_syncRoot)
                {
                    return MergeSorter.Sort(_cachedEvents, (a, b) => a.Date.CompareTo(b.Date));
                }
            }
        }

        public async ValueTask<Event?> GetEventByIdAsync(int id)
        {
            try
            {
                using var response = await _httpClient.GetAsync($"api/events/{id}");
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }

                if (response.IsSuccessStatusCode)
                {
                    var payload = await response.Content.ReadAsStringAsync();
                    var envelope = JsonSerializer.Deserialize<ApiEnvelope<EventDto>>(payload, JsonOptions);
                    var envelopeEvent = envelope?.Data != null ? ToDomain(envelope.Data) : null;
                    if (envelopeEvent != null)
                    {
                        lock (_syncRoot)
                        {
                            _eventIndex.InsertOrUpdate(envelopeEvent.Id, envelopeEvent);
                        }

                        return envelopeEvent;
                    }

                    var dtoEvent = JsonSerializer.Deserialize<EventDto>(payload, JsonOptions);
                    if (dtoEvent != null)
                    {
                        var remoteEvent = ToDomain(dtoEvent);
                        lock (_syncRoot)
                        {
                            _eventIndex.InsertOrUpdate(remoteEvent.Id, remoteEvent);
                        }

                        return remoteEvent;
                    }

                    var domainEvent = JsonSerializer.Deserialize<Event>(payload, JsonOptions);
                    if (domainEvent != null)
                    {
                        lock (_syncRoot)
                        {
                            _eventIndex.InsertOrUpdate(domainEvent.Id, domainEvent);
                        }

                        return domainEvent;
                    }
                }

                lock (_syncRoot)
                {
                    var found = _eventIndex.TryGetValue(id, out var ev);
                    if (!found)
                    {
                        _logger.LogDebug("Event id {EventId} was not found in AVL index.", id);
                    }

                    return ev;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Remote event detail retrieval failed for {EventId}; checking local cache.", id);
                lock (_syncRoot)
                {
                    _eventIndex.TryGetValue(id, out var cached);
                    return cached;
                }
            }
        }

        public async ValueTask<bool> TryRegisterAttendeeAsync(int eventId)
        {
            try
            {
                var request = new EventRegistrationRequest { EventId = eventId };
                using var response = await _httpClient.PostAsJsonAsync($"api/events/{eventId}/register", request);
                if (response.IsSuccessStatusCode)
                {
                    var payload = await response.Content.ReadAsStringAsync();
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        var envelope = JsonSerializer.Deserialize<ApiEnvelope<object>>(payload, JsonOptions);
                        if (envelope != null && !envelope.Success)
                        {
                            return false;
                        }
                    }

                    lock (_syncRoot)
                    {
                        if (_eventIndex.TryGetValue(eventId, out var ev) && ev != null && ev.RegisteredAttendees < ev.Capacity)
                        {
                            ev.RegisteredAttendees++;
                        }
                    }

                    return true;
                }

                if (response.StatusCode != HttpStatusCode.NotFound)
                {
                    _logger.LogWarning("Remote registration endpoint returned HTTP {StatusCode}; using local registration fallback.", (int)response.StatusCode);
                }

                return TryRegisterAttendee(eventId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Remote registration request failed for event {EventId}; using local fallback.", eventId);
                return TryRegisterAttendee(eventId);
            }
        }

        private static Event ToDomain(EventDto dto)
        {
            return new Event
            {
                Id = dto.Id,
                Name = dto.Name,
                Description = dto.Description,
                Date = dto.Date,
                Location = dto.Location,
                Category = dto.Category,
                Capacity = dto.Capacity,
                RegisteredAttendees = dto.RegisteredAttendees
            };
        }

        public bool TryRegisterAttendee(int eventId)
        {
            try
            {
                lock (_syncRoot)
                {
                    if (!_eventIndex.TryGetValue(eventId, out var ev) || ev == null)
                    {
                        _logger.LogWarning("Registration attempt failed: event {EventId} does not exist.", eventId);
                        return false;
                    }

                    if (ev.Capacity <= 0)
                    {
                        _logger.LogWarning("Registration attempt failed: event {EventId} has invalid capacity.", eventId);
                        return false;
                    }

                    if (ev.RegisteredAttendees >= ev.Capacity)
                    {
                        _logger.LogDebug("Registration attempt rejected: event {EventId} is full.", eventId);
                        return false;
                    }

                    ev.RegisteredAttendees++;
                    _logger.LogDebug("Registered attendee for event {EventId}. Count: {Registered}/{Capacity}", eventId, ev.RegisteredAttendees, ev.Capacity);
                    return true;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Registration attempt failed with exception for event {EventId}.", eventId);
                return false;
            }
        }

        private void ApplyEventsSnapshot(List<Event> source)
        {
            _cachedEvents.Clear();
            _cachedEvents.AddRange(source);

            _eventIndex = new AvlTree<int, Event>();
            foreach (var ev in _cachedEvents)
            {
                _eventIndex.InsertOrUpdate(ev.Id, ev);
            }
        }

        private static List<Event> CreateSampleEvents()
        {
            return new List<Event>
            {
                new Event
                {
                    Id = 1,
                    Name = "Annual Tech Conference 2026",
                    Description = "Join industry leaders for cutting-edge technology discussions and networking.",
                    Date = new DateTime(2026, 04, 15, 09, 00, 0),
                    Location = "San Francisco Convention Center",
                    Category = "Technology",
                    Capacity = 500,
                    RegisteredAttendees = 342
                },
                new Event
                {
                    Id = 2,
                    Name = "Summer Networking Gala",
                    Description = "Exclusive evening event for professionals to connect and build relationships.",
                    Date = new DateTime(2026, 05, 22, 18, 30, 0),
                    Location = "Downtown Ballroom",
                    Category = "Networking",
                    Capacity = 200,
                    RegisteredAttendees = 156
                },
                new Event
                {
                    Id = 3,
                    Name = "Product Launch Party",
                    Description = "Celebrate the launch of our latest innovative product.",
                    Date = new DateTime(2026, 03, 20, 14, 00, 0),
                    Location = "Innovation Hub",
                    Category = "Product",
                    Capacity = 150,
                    RegisteredAttendees = 150
                },
                new Event
                {
                    Id = 4,
                    Name = "Team Retreat & Workshop",
                    Description = "Strategic planning and team building for companies.",
                    Date = new DateTime(2026, 06, 10, 08, 30, 0),
                    Location = "Mountain Resort",
                    Category = "Workshop",
                    Capacity = 80,
                    RegisteredAttendees = 45
                },
                new Event
                {
                    Id = 5,
                    Name = "Business Development Summit",
                    Description = "Explore new business opportunities and partnerships.",
                    Date = new DateTime(2026, 07, 08, 10, 00, 0),
                    Location = "Executive Plaza",
                    Category = "Business",
                    Capacity = 300,
                    RegisteredAttendees = 198
                }
            };
        }
    }
}
