using DefendrAntiCheatBackend.Services;
using Microsoft.AspNetCore.SignalR;
using System.Collections.Generic;
using System.Text.Json;

namespace DefendrAntiCheatBackend.Hubs
{
    public class ScoreboardHub : Hub
    {
        private readonly ScoreboardService _scoreboardService;
        private readonly AuthService _authService;

        public ScoreboardHub(ScoreboardService scoreboardService, AuthService authService)
        {
            _scoreboardService = scoreboardService;
            _authService = authService;
        }

        public override async Task OnConnectedAsync()
        {
            await base.OnConnectedAsync();
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            await base.OnDisconnectedAsync(exception);
        }

        public async Task JoinRoom(string serverCode)
        {
            if (!_authService.IsServerCodeValid(serverCode))
            {
                await Clients.Caller.SendAsync("error", new { reason = "invalid_server_code" });
                Context.Abort();
                return;
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, serverCode);
            await Clients.Caller.SendAsync("joined", new { serverCode });
        }

        public async Task SendPlayerUpdate(string serverCode, Dictionary<string, object> payload)
        {
            if (!_authService.IsServerCodeValid(serverCode))
            {
                await Clients.Caller.SendAsync("error", new { reason = "invalid_server_code" });
                return;
            }

            // Validate server_code in payload matches
            var payloadCode = payload.GetValueOrDefault("server_code")?.ToString();
            if (string.IsNullOrEmpty(payloadCode) || !string.Equals(payloadCode, serverCode, StringComparison.OrdinalIgnoreCase))
            {
                await Clients.Caller.SendAsync("error", new { reason = "server_code_mismatch" });
                return;
            }

            _scoreboardService.IngestPlayerUpdate(serverCode, payload);

            // Broadcast update to all clients in the room
            var snapshot = _scoreboardService.GetSnapshot(serverCode);
            if (snapshot != null)
            {
                await Clients.Group(serverCode).SendAsync("snapshot", snapshot);
            }

            await Clients.Caller.SendAsync("ack", new { status = "ok" });
        }
    }
}


