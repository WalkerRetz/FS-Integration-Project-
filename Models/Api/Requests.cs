using System.Text.Json.Serialization;

namespace MyBlazorApp.Models.Api
{
    public sealed class EventRegistrationRequest
    {
        [JsonPropertyName("eventId")]
        public int EventId { get; set; }
    }

    public sealed class CreateRegistrationRequest
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("email")]
        public string Email { get; set; } = string.Empty;

        [JsonPropertyName("eventId")]
        public int EventId { get; set; }
    }
}
