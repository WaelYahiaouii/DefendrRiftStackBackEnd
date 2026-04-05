using DefendrAntiCheatBackend.Server;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace DefendrAntiCheatBackend.Services
{
    public class ScoreboardService
    {
        private readonly ConcurrentDictionary<string, ScoreboardState> _gameStates = new();
        private readonly AuthService _authService;

        public ScoreboardService(AuthService authService)
        {
            _authService = authService;
        }

        public ScoreboardState GetOrCreateState(string serverCode)
        {
            if (!_authService.IsServerCodeValid(serverCode))
            {
                throw new ArgumentException("Invalid server code");
            }

            return _gameStates.GetOrAdd(serverCode, _ => new ScoreboardState());
        }

        public void IngestPlayerUpdate(string serverCode, Dictionary<string, object> payload)
        {
            var state = GetOrCreateState(serverCode);
            state.IngestPlayerUpdate(payload);
        }

        public Dictionary<string, object>? GetSnapshot(string serverCode)
        {
            if (!_gameStates.TryGetValue(serverCode, out var state))
            {
                return null;
            }

            return state.BuildSnapshot();
        }

        public Dictionary<string, object>? GetTeamSummary(string serverCode)
        {
            var snapshot = GetSnapshot(serverCode);
            if (snapshot == null)
            {
                return null;
            }

            var blueCount = GetPlayerCount(snapshot, "blue");
            var redCount = GetPlayerCount(snapshot, "red");

            return new Dictionary<string, object>
            {
                ["blue"] = new Dictionary<string, object>
                {
                    ["count"] = blueCount,
                    ["active"] = blueCount > 0
                },
                ["red"] = new Dictionary<string, object>
                {
                    ["count"] = redCount,
                    ["active"] = redCount > 0
                }
            };
        }

        private static int GetPlayerCount(Dictionary<string, object> snapshot, string teamKey)
        {
            if (!snapshot.TryGetValue(teamKey, out var teamObj))
            {
                return 0;
            }

            if (teamObj is Dictionary<string, object> teamDict && teamDict.TryGetValue("players", out var playersObj))
            {
                if (playersObj is System.Collections.IEnumerable enumerable)
                {
                    var count = 0;
                    foreach (var _ in enumerable)
                    {
                        count++;
                    }
                    return count;
                }
            }

            return 0;
        }

        public void ClearState(string serverCode)
        {
            _gameStates.TryRemove(serverCode, out _);
        }
    }
}


