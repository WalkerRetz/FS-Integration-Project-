using MyBlazorApp.Models;
using MyBlazorApp.Models.Api;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System;

namespace MyBlazorApp.Services
{
    public class RegistrationService
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        private readonly List<Registration> _registrations = new();
        private int _nextId = 1;
        private readonly EventDataService _eventDataService;
        private readonly PriorityTaskScheduler _taskScheduler;
        private readonly ILogger<RegistrationService> _logger;
        private readonly HttpClient _httpClient;

        public RegistrationService(
            EventDataService eventDataService,
            PriorityTaskScheduler taskScheduler,
            HttpClient httpClient,
            ILogger<RegistrationService> logger)
        {
            _eventDataService = eventDataService;
            _taskScheduler = taskScheduler;
            _httpClient = httpClient;
            _logger = logger;
        }

        public async Task<(bool Success, string? Error)> RegisterAsync(Registration reg)
        {
            try
            {
                ArgumentNullException.ThrowIfNull(reg);

                var context = new System.ComponentModel.DataAnnotations.ValidationContext(reg);
                var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
                if (!System.ComponentModel.DataAnnotations.Validator.TryValidateObject(reg, context, results, true))
                {
                    var msg = string.Join("; ", results.Select(r => r.ErrorMessage));
                    _logger.LogWarning("Registration validation failed for event {EventId}: {Message}", reg.EventId, msg);
                    return (false, msg);
                }

                var remoteResult = await TryRegisterRemoteAsync(reg);
                if (!remoteResult.Success && !remoteResult.UsedFallback)
                {
                    return (false, remoteResult.Error ?? "Registration failed.");
                }

                if (remoteResult.UsedFallback)
                {
                    var success = await _eventDataService.TryRegisterAttendeeAsync(reg.EventId);
                    if (!success)
                    {
                        return (false, "Event is full or does not exist.");
                    }
                }

                if (remoteResult.RemoteRegistration != null)
                {
                    reg.Id = remoteResult.RemoteRegistration.Id;
                    reg.RegisteredAt = remoteResult.RemoteRegistration.RegisteredAt;
                }
                else
                {
                    reg.Id = _nextId++;
                    reg.RegisteredAt = DateTime.UtcNow;
                }

                _registrations.Add(reg);

                _taskScheduler.Enqueue(
                    name: $"registration-audit-{reg.Id}",
                    priority: 1,
                    work: _ =>
                    {
                        _logger.LogDebug("Audit: registration {RegistrationId} recorded for event {EventId}.", reg.Id, reg.EventId);
                        return Task.CompletedTask;
                    });

                _ = _taskScheduler.ExecuteNextAsync();
                return (true, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during registration execution.");
                return (false, "Unexpected error occurred while processing registration.");
            }
        }

        public async Task<List<Registration>> GetRegistrationsAsync()
        {
            try
            {
                using var response = await _httpClient.GetAsync("api/registrations");
                if (response.IsSuccessStatusCode)
                {
                    var payload = await response.Content.ReadAsStringAsync();
                    var envelope = JsonSerializer.Deserialize<ApiEnvelope<List<RegistrationDto>>>(payload, JsonOptions);
                    var envelopeRegs = envelope?.Data?.Select(ToDomain).ToList();
                    if (envelopeRegs != null)
                    {
                        return envelopeRegs;
                    }

                    var dtoRegs = JsonSerializer.Deserialize<List<RegistrationDto>>(payload, JsonOptions);
                    if (dtoRegs != null)
                    {
                        return dtoRegs.Select(ToDomain).ToList();
                    }

                    var remoteRegs = JsonSerializer.Deserialize<List<Registration>>(payload, JsonOptions);
                    if (remoteRegs != null)
                    {
                        return remoteRegs;
                    }
                }

                if (response.StatusCode != HttpStatusCode.NotFound)
                {
                    _logger.LogWarning("Remote registrations endpoint returned HTTP {StatusCode}; using local cache.", (int)response.StatusCode);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Remote registrations retrieval failed; using local cache.");
            }

            return _registrations.ToList();
        }

        public async Task<List<Registration>> GetRegistrationsForEventAsync(int eventId)
        {
            try
            {
                using var response = await _httpClient.GetAsync($"api/events/{eventId}/registrations");
                if (response.IsSuccessStatusCode)
                {
                    var payload = await response.Content.ReadAsStringAsync();
                    var envelope = JsonSerializer.Deserialize<ApiEnvelope<List<RegistrationDto>>>(payload, JsonOptions);
                    var envelopeRegs = envelope?.Data?.Select(ToDomain).ToList();
                    if (envelopeRegs != null)
                    {
                        return envelopeRegs;
                    }

                    var dtoRegs = JsonSerializer.Deserialize<List<RegistrationDto>>(payload, JsonOptions);
                    if (dtoRegs != null)
                    {
                        return dtoRegs.Select(ToDomain).ToList();
                    }

                    var remoteRegs = JsonSerializer.Deserialize<List<Registration>>(payload, JsonOptions);
                    if (remoteRegs != null)
                    {
                        return remoteRegs;
                    }
                }

                if (response.StatusCode != HttpStatusCode.NotFound)
                {
                    _logger.LogWarning("Remote event registrations endpoint returned HTTP {StatusCode}; using local cache.", (int)response.StatusCode);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Remote event registrations retrieval failed for event {EventId}; using local cache.", eventId);
            }

            return _registrations.Where(r => r.EventId == eventId).ToList();
        }

        private async Task<(bool Success, string? Error, bool UsedFallback, RegistrationDto? RemoteRegistration)> TryRegisterRemoteAsync(Registration reg)
        {
            try
            {
                var request = new CreateRegistrationRequest
                {
                    Name = reg.Name,
                    Email = reg.Email,
                    EventId = reg.EventId
                };

                using var response = await _httpClient.PostAsJsonAsync("api/registrations", request);
                if (response.IsSuccessStatusCode)
                {
                    var payload = await response.Content.ReadAsStringAsync();
                    var envelope = JsonSerializer.Deserialize<ApiEnvelope<RegistrationDto>>(payload, JsonOptions);
                    if (envelope != null)
                    {
                        if (!envelope.Success)
                        {
                            return (false, envelope.Message ?? "Registration rejected by backend.", false, null);
                        }

                        return (true, null, false, envelope.Data);
                    }

                    var created = JsonSerializer.Deserialize<RegistrationDto>(payload, JsonOptions);
                    return (true, null, false, created);
                }

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return (false, null, true, null);
                }

                var serverMessage = await response.Content.ReadAsStringAsync();
                var error = string.IsNullOrWhiteSpace(serverMessage)
                    ? $"Backend registration request failed with HTTP {(int)response.StatusCode}."
                    : serverMessage;
                _logger.LogWarning("Remote registration rejected for event {EventId}: {Error}", reg.EventId, error);
                return (false, error, false, null);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "Remote registration endpoint unavailable; using fallback mode.");
                return (false, null, true, null);
            }
        }

        private static Registration ToDomain(RegistrationDto dto)
        {
            return new Registration
            {
                Id = dto.Id,
                Name = dto.Name,
                Email = dto.Email,
                EventId = dto.EventId,
                RegisteredAt = dto.RegisteredAt
            };
        }
    }
}
