using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.JSInterop;
using Microsoft.Extensions.Logging;

namespace MyBlazorApp.Services
{
    public class UserSessionService
    {
        private readonly IJSRuntime _js;
        private readonly ILogger<UserSessionService> _logger;

        public UserSessionService(IJSRuntime js, ILogger<UserSessionService> logger)
        {
            _js = js;
            _logger = logger;
        }

        public string? UserName { get; private set; }
        public string? Email { get; private set; }
        public Guid SessionId { get; private set; } = Guid.NewGuid();

        public async Task SetUserAsync(string name, string email)
        {
            try
            {
                UserName = name;
                Email = email;
                SessionId = Guid.NewGuid();
                await _js.InvokeVoidAsync("eventEaseSession.set", "user", new { name, email, sessionId = SessionId.ToString() });
                _logger.LogDebug("User session set for {Email}.", email);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to persist user session for {Email}.", email);
                throw;
            }
        }

        public async Task LoadAsync()
        {
            try
            {
                var data = await _js.InvokeAsync<JsonElement?>("eventEaseSession.get", "user");
                if (data.HasValue)
                {
                    var elem = data.Value;
                    if (elem.TryGetProperty("name", out var n)) UserName = n.GetString();
                    if (elem.TryGetProperty("email", out var e)) Email = e.GetString();
                    if (elem.TryGetProperty("sessionId", out var s) && Guid.TryParse(s.GetString(), out var g)) SessionId = g;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load user session state from browser storage.");
            }
        }

        public async Task ClearAsync()
        {
            try
            {
                UserName = null;
                Email = null;
                SessionId = Guid.NewGuid();
                await _js.InvokeVoidAsync("eventEaseSession.remove", "user");
                _logger.LogDebug("User session cleared.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to clear user session.");
                throw;
            }
        }
    }
}
