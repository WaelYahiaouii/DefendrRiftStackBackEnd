using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DefendrAntiCheatBackend.Server
{
    public class ScoreboardState
    {
        private readonly ConcurrentDictionary<(string side, string lane), PlayerState> _players = new();
        private readonly ObjectiveState _objectives = new();
        private readonly List<Dictionary<string, object>> _objectiveEvents = new();
        private readonly HashSet<int> _seenEventIds = new();
        private readonly Dictionary<string, string> _riotIdToSide = new();
        private (string side, string lane)? _eventSource = null;
        private readonly object _lock = new();

        public void IngestPlayerUpdate(Dictionary<string, object> payload)
        {
            // Check if this is raw data that needs processing
            var rawData = payload.GetValueOrDefault("raw_data");
            if (rawData != null)
            {
                // Process raw data on server side (like Python server does)
                var identity = new Dictionary<string, object>
                {
                    ["name"] = payload.GetValueOrDefault("name") ?? "",
                    ["side"] = payload.GetValueOrDefault("side") ?? "",
                    ["lane"] = payload.GetValueOrDefault("lane") ?? "",
                    ["timestamp"] = payload.GetValueOrDefault("timestamp") ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    ["sequence"] = payload.GetValueOrDefault("sequence") ?? 0
                };

                var includeEvents = payload.GetValueOrDefault("include_events") is bool ie && ie;
                var transportObj = payload.GetValueOrDefault("transport");
                var transportType = "websocket";
                if (transportObj is Dictionary<string, object> transportDict)
                {
                    transportType = transportDict.GetValueOrDefault("type")?.ToString() ?? "websocket";
                }

                // Extract raw_data (might be JsonElement or Dictionary)
                Dictionary<string, object>? rawDataDict = null;
                if (rawData is Dictionary<string, object> dict)
                {
                    rawDataDict = dict;
                }
                else if (rawData is JsonElement jsonElement && jsonElement.ValueKind == JsonValueKind.Object)
                {
                    rawDataDict = JsonSerializer.Deserialize<Dictionary<string, object>>(jsonElement.GetRawText());
                }
                else if (rawData is string jsonString)
                {
                    rawDataDict = JsonSerializer.Deserialize<Dictionary<string, object>>(jsonString);
                }

                if (rawDataDict != null)
                {
                    payload = DataProcessor.ProcessPlayerPayload(identity, rawDataDict, includeEvents, transportType);
                }
            }

            var side = payload.GetValueOrDefault("side")?.ToString() ?? "";
            var lane = payload.GetValueOrDefault("lane")?.ToString() ?? "";
            var name = payload.GetValueOrDefault("name")?.ToString() ?? "";

            if (string.IsNullOrEmpty(side) || string.IsNullOrEmpty(lane))
                return;

            var key = (side, lane);
            var player = _players.GetOrAdd(key, _ => new PlayerState { Side = side, Lane = lane, Name = name });
            
            lock (_lock)
            {
                player.Name = name;
                player.LastSeen = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                player.Payload = payload;

                // Update riotIdGameName mapping
                var riotIdGameName = payload.GetValueOrDefault("riot_id_game_name")?.ToString();
                if (!string.IsNullOrEmpty(riotIdGameName))
                {
                    _riotIdToSide[riotIdGameName.ToLower()] = side;
                }

                // Only process objectives/events from the designated event source to avoid duplicates
                // All players have the same event data, so we only need one source
                var isEventSource = payload.GetValueOrDefault("include_events") is bool ie && ie;
                var clientObjectives = payload.GetValueOrDefault("objectives");

                // Set event source priority:
                // 1. Player with include_events=True flag (explicit event source)
                // 2. First player with objectives data (fallback)
                if (_eventSource == null)
                {
                    if (isEventSource)
                    {
                        _eventSource = key;
                    }
                    else if (clientObjectives != null)
                    {
                        _eventSource = key;
                    }
                }

                // Process objectives/events only from the designated event source
                if (_eventSource == key && clientObjectives is Dictionary<string, object> objectivesDict)
                {
                    MergeObjectives(objectivesDict);

                    if (isEventSource)
                    {
                        var events = payload.GetValueOrDefault("events");
                        if (events is IEnumerable<object> eventList)
                        {
                            IngestEvents(eventList);
                        }
                    }
                }
            }
        }

        private void MergeObjectives(Dictionary<string, object> clientObjectives)
        {
            if (clientObjectives.TryGetValue("dragon", out var dragonObj) && dragonObj is Dictionary<string, object> dragons)
            {
                foreach (var side in new[] { "blue", "red" })
                {
                    if (!dragons.TryGetValue(side, out var sideValue) || sideValue is not List<object> sideDragons)
                        continue;

                    var existing = new HashSet<(double at, string type)>();
                    foreach (var d in _objectives.Dragons[side])
                    {
                        var at = d.GetValueOrDefault("at") is double atVal ? atVal : 0.0;
                        var type = d.GetValueOrDefault("type")?.ToString() ?? "";
                        existing.Add((at, type));
                    }

                    foreach (var dragonEntry in sideDragons)
                    {
                        if (dragonEntry is Dictionary<string, object> dragon)
                        {
                            var at = dragon.GetValueOrDefault("at") is double atVal ? atVal : 0.0;
                            var type = dragon.GetValueOrDefault("type")?.ToString() ?? "";
                            if (existing.Add((at, type)))
                            {
                                _objectives.Dragons[side].Add(dragon);
                            }
                        }
                    }

                    _objectives.Dragons[side].Sort((a, b) =>
                    {
                        var atA = a.GetValueOrDefault("at") is double atAVal ? atAVal : 0.0;
                        var atB = b.GetValueOrDefault("at") is double atBVal ? atBVal : 0.0;
                        return atA.CompareTo(atB);
                    });
                }
            }

            if (clientObjectives.TryGetValue("baron", out var baronObj) && baronObj is Dictionary<string, object> barons)
            {
                foreach (var side in new[] { "blue", "red" })
                {
                    if (!barons.TryGetValue(side, out var value))
                        continue;

                    var count = GetIntValue(value);
                    _objectives.Barons[side] = Math.Max(_objectives.Barons[side], count);
                }
            }

            if (clientObjectives.TryGetValue("tower", out var towerObj) && towerObj is Dictionary<string, object> towers)
            {
                foreach (var side in new[] { "blue", "red" })
                {
                    if (!towers.TryGetValue(side, out var value))
                        continue;

                    var count = GetIntValue(value);
                    _objectives.Towers[side] = Math.Max(_objectives.Towers[side], count);
                }
            }

            if (clientObjectives.TryGetValue("atakhan", out var atakhanObj) && atakhanObj is Dictionary<string, object> atakhan)
            {
                foreach (var side in new[] { "blue", "red" })
                {
                    if (!atakhan.TryGetValue(side, out var value))
                        continue;

                    var count = GetIntValue(value);
                    _objectives.Atakhan[side] = Math.Max(_objectives.Atakhan[side], count);
                }
            }

            if (clientObjectives.TryGetValue("herald", out var heraldObj) && heraldObj is Dictionary<string, object> herald)
            {
                foreach (var side in new[] { "blue", "red" })
                {
                    if (!herald.TryGetValue(side, out var value))
                        continue;

                    var count = GetIntValue(value);
                    _objectives.Herald[side] = Math.Max(_objectives.Herald[side], count);
                }
            }

            if (clientObjectives.TryGetValue("grubbies", out var grubbiesObj) && grubbiesObj is Dictionary<string, object> grubbies)
            {
                foreach (var side in new[] { "blue", "red" })
                {
                    if (!grubbies.TryGetValue(side, out var value))
                        continue;

                    var count = GetIntValue(value);
                    _objectives.Grubbies[side] = Math.Max(_objectives.Grubbies[side], count);
                }
            }
        }

        private void IngestEvents(IEnumerable<object> events)
        {
            foreach (var evtObj in events)
            {
                if (evtObj is not Dictionary<string, object> evt)
                    continue;

                var eventId = GetIntValue(evt.GetValueOrDefault("EventID"));
                if (eventId == 0 || !_seenEventIds.Add(eventId))
                    continue;

                _objectiveEvents.Add(evt);
            }

            _objectiveEvents.Sort((a, b) =>
            {
                var atA = GetDoubleValue(a.GetValueOrDefault("EventTime"));
                var atB = GetDoubleValue(b.GetValueOrDefault("EventTime"));
                return atA.CompareTo(atB);
            });
        }

        private int GetIntValue(object? value)
        {
            if (value is int i) return i;
            if (value is long l) return (int)l;
            if (value is JsonElement je && je.ValueKind == JsonValueKind.Number) return je.GetInt32();
            if (int.TryParse(value?.ToString(), out var parsed)) return parsed;
            return 0;
        }

        private double GetDoubleValue(object? value)
        {
            if (value is double d) return d;
            if (value is float f) return f;
            if (value is int i) return i;
            if (value is long l) return l;
            if (value is JsonElement je && je.ValueKind == JsonValueKind.Number && je.TryGetDouble(out var jeVal)) return jeVal;
            if (double.TryParse(value?.ToString(), out var parsed)) return parsed;
            return 0.0;
        }

        public Dictionary<string, object> BuildSnapshot()
        {
            lock (_lock)
            {
                var bluePlayers = _players.Values.Where(p => p.Side == "blue").ToList();
                var redPlayers = _players.Values.Where(p => p.Side == "red").ToList();

                return new Dictionary<string, object>
                {
                    ["blue"] = BuildTeamSnapshot("blue", bluePlayers),
                    ["red"] = BuildTeamSnapshot("red", redPlayers),
                    ["lane_gold_diff"] = BuildLaneGoldDiff(),
                    ["objective_events"] = _objectiveEvents.Select(evt => new Dictionary<string, object>(evt)).ToList(),
                    ["last_update"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                };
            }
        }

        private Dictionary<string, object> BuildTeamSnapshot(string side, List<PlayerState> players)
        {
            var sortedPlayers = players.OrderBy(p => GetLaneOrder(p.Lane)).Select(p => p.ToSnapshot()).ToList();
            var totalKills = sortedPlayers.Sum(p => ((Dictionary<string, object>)p["kda"]).GetValueOrDefault("kills", 0) is int k ? k : 0);
            var totalGold = sortedPlayers.Sum(p => p.GetValueOrDefault("gold", 0) is int g ? g : 0);

            var objectives = _objectives.ToSnapshot();
            var teamObjectives = new Dictionary<string, object>
            {
                ["dragon"] = objectives.Dragons.ContainsKey(side) ? objectives.Dragons[side] : new List<Dictionary<string, object>>(),
                ["baron"] = objectives.Barons.ContainsKey(side) ? objectives.Barons[side] : 0,
                ["tower"] = objectives.Towers.ContainsKey(side) ? objectives.Towers[side] : 0,
                ["atakhan"] = objectives.Atakhan.ContainsKey(side) ? objectives.Atakhan[side] : 0,
                ["herald"] = objectives.Herald.ContainsKey(side) ? objectives.Herald[side] : 0,
                ["grubbies"] = objectives.Grubbies.ContainsKey(side) ? objectives.Grubbies[side] : 0
            };

            return new Dictionary<string, object>
            {
                ["kills"] = totalKills,
                ["gold"] = totalGold,
                ["players"] = sortedPlayers,
                ["objectives"] = teamObjectives
            };
        }

        private Dictionary<string, int> BuildLaneGoldDiff()
        {
            var diffs = new Dictionary<string, int>();
            var lanes = new[] { "top", "jungle", "mid", "adc", "support" };

            foreach (var lane in lanes)
            {
                var blue = _players.GetValueOrDefault(("blue", lane));
                var red = _players.GetValueOrDefault(("red", lane));
                if (blue != null && red != null)
                {
                    var blueGold = blue.Payload.GetValueOrDefault("gold", 0) is int bg ? bg : 0;
                    var redGold = red.Payload.GetValueOrDefault("gold", 0) is int rg ? rg : 0;
                    diffs[lane] = blueGold - redGold;
                }
            }

            return diffs;
        }

        private int GetLaneOrder(string lane) => lane switch
        {
            "top" => 0,
            "jungle" => 1,
            "mid" => 2,
            "adc" => 3,
            "support" => 4,
            _ => 99
        };
    }

    public class PlayerState
    {
        public string Side { get; set; } = "";
        public string Lane { get; set; } = "";
        public string Name { get; set; } = "";
        public long LastSeen { get; set; }
        public Dictionary<string, object> Payload { get; set; } = new();

        public bool IsStale() => (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - LastSeen) > 3;

        public Dictionary<string, object> ToSnapshot()
        {
            var kda = Payload.GetValueOrDefault("kda", new Dictionary<string, object>()) as Dictionary<string, object> ?? new();
            var kills = kda.GetValueOrDefault("kills", 0) is int k ? k : 0;
            var deaths = kda.GetValueOrDefault("deaths", 0) is int d ? d : 0;
            var assists = kda.GetValueOrDefault("assists", 0) is int a ? a : 0;

            return new Dictionary<string, object>
            {
                ["name"] = Name,
                ["lane"] = Lane,
                ["side"] = Side,
                ["stale"] = IsStale(),
                ["kda"] = kda,
                ["kda_string"] = $"{kills}/{deaths}/{assists}",
                ["gold"] = Payload.GetValueOrDefault("gold", 0),
                ["current_gold"] = Payload.GetValueOrDefault("current_gold", 0),
                ["level"] = Payload.GetValueOrDefault("level", 0),
                ["items"] = Payload.GetValueOrDefault("items", new List<object>()),
                ["creep_score"] = Payload.GetValueOrDefault("creep_score", 0),
                ["ward_score"] = Payload.GetValueOrDefault("ward_score", 0),
                ["summoner_spells"] = Payload.GetValueOrDefault("summoner_spells", new List<object>()),
                ["stats"] = Payload.GetValueOrDefault("stats", new Dictionary<string, object>()),
                ["runes"] = Payload.GetValueOrDefault("runes", new Dictionary<string, object>()),
                ["abilities"] = Payload.GetValueOrDefault("abilities", new Dictionary<string, object>()),
                ["game_time"] = Payload.GetValueOrDefault("game_time", 0.0),
                ["timestamp"] = Payload.GetValueOrDefault("timestamp", 0.0),
                ["sequence"] = Payload.GetValueOrDefault("sequence", 0),
                ["transport"] = Payload.GetValueOrDefault("transport", new Dictionary<string, object>()),
                ["riot_id_game_name"] = Payload.GetValueOrDefault("riot_id_game_name", ""),
                ["riot_id_tag_line"] = Payload.GetValueOrDefault("riot_id_tag_line", "")
            };
        }
    }

    public class ObjectiveState
    {
        public Dictionary<string, List<Dictionary<string, object>>> Dragons { get; } = new()
        {
            ["blue"] = new List<Dictionary<string, object>>(),
            ["red"] = new List<Dictionary<string, object>>()
        };

        public Dictionary<string, int> Barons { get; } = new()
        {
            ["blue"] = 0,
            ["red"] = 0
        };

        public Dictionary<string, int> Towers { get; } = new()
        {
            ["blue"] = 0,
            ["red"] = 0
        };

        public Dictionary<string, int> Atakhan { get; } = new()
        {
            ["blue"] = 0,
            ["red"] = 0
        };

        public Dictionary<string, int> Herald { get; } = new()
        {
            ["blue"] = 0,
            ["red"] = 0
        };

        public Dictionary<string, int> Grubbies { get; } = new()
        {
            ["blue"] = 0,
            ["red"] = 0
        };

        public ObjectiveSnapshot ToSnapshot()
        {
            return new ObjectiveSnapshot
            {
                Dragons = Dragons,
                Barons = Barons,
                Towers = Towers,
                Atakhan = Atakhan,
                Herald = Herald,
                Grubbies = Grubbies
            };
        }
    }

    public class ObjectiveSnapshot
    {
        public Dictionary<string, List<Dictionary<string, object>>> Dragons { get; set; } = new();
        public Dictionary<string, int> Barons { get; set; } = new();
        public Dictionary<string, int> Towers { get; set; } = new();
        public Dictionary<string, int> Atakhan { get; set; } = new();
        public Dictionary<string, int> Herald { get; set; } = new();
        public Dictionary<string, int> Grubbies { get; set; } = new();
    }
}

