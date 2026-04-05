using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DefendrAntiCheatBackend.Server
{
    public static class DataProcessor
    {
        private static readonly Dictionary<int, string> TeamIds = new()
        {
            { 100, "blue" },
            { 200, "red" }
        };

        private static readonly Dictionary<string, string> TeamNameMap = new()
        {
            { "order", "blue" },
            { "chaos", "red" },
            { "blue", "blue" },
            { "red", "red" },
            { "100", "blue" },
            { "200", "red" }
        };

        public static Dictionary<string, object> ProcessPlayerPayload(
            Dictionary<string, object> identity,
            Dictionary<string, object> rawData,
            bool includeEvents,
            string transportType)
        {
            var activePlayer = GetDictionary(rawData, "activePlayer") ?? new Dictionary<string, object>();
            var gameData = GetDictionary(rawData, "gameData") ?? new Dictionary<string, object>();
            
            // Events are nested: rawData["events"]["Events"] - array of event objects
            var events = new List<Dictionary<string, object>>();
            var eventsContainer = GetDictionary(rawData, "events");
            if (eventsContainer != null)
            {
                events = GetList<Dictionary<string, object>>(eventsContainer, "Events") ?? new List<Dictionary<string, object>>();
            }
            else
            {
                // Fallback: try direct "Events" key at root
                events = GetList<Dictionary<string, object>>(rawData, "Events") ?? new List<Dictionary<string, object>>();
            }
            
            System.Diagnostics.Debug.WriteLine($"[DataProcessor] Found {events.Count} events in raw data");

            var riotidSideIndex = BuildRiotIdSideIndex(rawData);
            var allPlayerEntry = FindAllPlayerEntry(rawData, activePlayer) ?? new Dictionary<string, object>();

            // Get scores (KDA)
            var scores = GetDictionary(allPlayerEntry, "scores") ?? GetDictionary(activePlayer, "scores") ?? new Dictionary<string, object>();

            // Get summoner spells
            var summonerSpells = GetDictionary(allPlayerEntry, "summonerSpells") ?? GetDictionary(activePlayer, "summonerSpells") ?? new Dictionary<string, object>();
            var spellOne = GetDictionary(summonerSpells, "summonerSpellOne");
            var spellTwo = GetDictionary(summonerSpells, "summonerSpellTwo");
            var spells = new List<string>();
            if (spellOne != null && spellOne.ContainsKey("displayName"))
            {
                var spellOneName = GetString(spellOne, "displayName");
                if (!string.IsNullOrEmpty(spellOneName))
                {
                    spells.Add(spellOneName);
                }
            }
            if (spellTwo != null && spellTwo.ContainsKey("displayName"))
            {
                var spellTwoName = GetString(spellTwo, "displayName");
                if (!string.IsNullOrEmpty(spellTwoName))
                {
                    spells.Add(spellTwoName);
                }
            }

            // Process items and calculate gold
            var itemEntries = GetList<Dictionary<string, object>>(allPlayerEntry, "items") 
                ?? GetList<Dictionary<string, object>>(activePlayer, "items") 
                ?? new List<Dictionary<string, object>>();

            var items = new List<Dictionary<string, object>>();
            int itemsGoldTotal = 0;

            foreach (var item in itemEntries)
            {
                var itemName = GetString(item, "displayName") ?? GetString(item, "name") ?? "";
                var itemGold = GetItemGold(itemName);
                if (itemGold == 0)
                {
                    itemGold = GetInt(item, "price");
                }
                var count = Math.Max(GetInt(item, "count"), 1);
                itemsGoldTotal += itemGold * count;

                items.Add(new Dictionary<string, object>
                {
                    ["name"] = itemName,
                    ["id"] = GetInt(item, "itemID") != 0 ? GetInt(item, "itemID") : GetInt(item, "id"),
                    ["count"] = count,
                    ["slot"] = GetInt(item, "slot"),
                    ["price"] = itemGold
                });
            }

            // Get abilities
            var abilities = GetDictionary(activePlayer, "abilities") ?? new Dictionary<string, object>();
            var abilitiesDict = new Dictionary<string, object>();
            foreach (var kvp in abilities)
            {
                if (kvp.Value is Dictionary<string, object> ability)
                {
                    abilitiesDict[kvp.Key] = new Dictionary<string, object>
                    {
                        ["level"] = GetInt(ability, "abilityLevel"),
                        ["cooldown"] = GetDouble(ability, "abilityCooldown")
                    };
                }
            }

            // Get champion stats
            var championStats = GetDictionary(activePlayer, "championStats") ?? new Dictionary<string, object>();
            var stats = new Dictionary<string, object>
            {
                ["attackDamage"] = GetDouble(championStats, "attackDamage"),
                ["abilityPower"] = GetDouble(championStats, "abilityPower"),
                ["armor"] = GetDouble(championStats, "armor"),
                ["magicResist"] = GetDouble(championStats, "magicResist"),
                ["attackSpeed"] = GetDouble(championStats, "attackSpeed"),
                ["critChance"] = GetDouble(championStats, "critChance"),
                ["critDamage"] = GetDouble(championStats, "critDamage"),
                ["lifeSteal"] = GetDouble(championStats, "lifeSteal"),
                ["spellVamp"] = GetDouble(championStats, "spellVamp")
            };

            // Get runes
            var runes = GetDictionary(activePlayer, "runes") ?? new Dictionary<string, object>();
            var keystone = GetDictionary(runes, "keystone");
            var primaryRunes = GetList<Dictionary<string, object>>(runes, "primaryRunes") ?? new List<Dictionary<string, object>>();
            var secondaryRunes = GetList<Dictionary<string, object>>(runes, "secondaryRunes") ?? new List<Dictionary<string, object>>();

            var runeData = new Dictionary<string, object>
            {
                ["keystone"] = keystone != null ? GetString(keystone, "displayName") ?? "" : "",
                ["primaries"] = primaryRunes.Select(r => GetString(r, "displayName") ?? "").Where(s => !string.IsNullOrEmpty(s)).ToList(),
                ["secondaries"] = secondaryRunes.Select(r => GetString(r, "displayName") ?? "").Where(s => !string.IsNullOrEmpty(s)).ToList()
            };

            // Derive objectives
            var objectiveSnapshot = DeriveObjectives(events, riotidSideIndex);

            // Calculate gold
            var currentGold = GetDouble(activePlayer, "currentGold");
            var totalGold = (int)(currentGold + itemsGoldTotal);

            // Build payload
            var payload = new Dictionary<string, object>
            {
                ["name"] = GetString(identity, "name") ?? "",
                ["side"] = GetString(identity, "side") ?? "",
                ["lane"] = GetString(identity, "lane") ?? "",
                ["timestamp"] = GetDouble(identity, "timestamp") != 0 ? GetDouble(identity, "timestamp") : DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ["game_time"] = GetDouble(gameData, "gameTime"),
                ["sequence"] = GetInt(identity, "sequence"),
                ["transport"] = new Dictionary<string, object> { ["type"] = transportType },
                ["kda"] = new Dictionary<string, object>
                {
                    ["kills"] = GetInt(scores, "kills"),
                    ["deaths"] = GetInt(scores, "deaths"),
                    ["assists"] = GetInt(scores, "assists")
                },
                ["gold"] = totalGold,
                ["current_gold"] = currentGold,
                ["creep_score"] = GetInt(scores, "creepScore"),
                ["ward_score"] = GetInt(scores, "wardScore"),
                ["level"] = GetInt(activePlayer, "level"),
                ["items"] = items,
                ["summoner_spells"] = spells,
                ["riot_id_game_name"] = GetString(allPlayerEntry, "riotIdGameName") ?? "",
                ["riot_id_tag_line"] = GetString(allPlayerEntry, "riotIdTagline") ?? GetString(allPlayerEntry, "riotIdTagLine") ?? "",
                ["abilities"] = abilitiesDict,
                ["stats"] = stats,
                ["runes"] = runeData,
                ["objectives"] = objectiveSnapshot,
                ["events"] = includeEvents ? events : new List<object>(),
                ["include_events"] = includeEvents
            };

            return payload;
        }

        private static Dictionary<string, string> BuildRiotIdSideIndex(Dictionary<string, object> raw)
        {
            var index = new Dictionary<string, string>();
            var allPlayers = GetList<Dictionary<string, object>>(raw, "allPlayers") ?? new List<Dictionary<string, object>>();

            foreach (var player in allPlayers)
            {
                var riotIdGameName = GetString(player, "riotIdGameName");
                var summonerName = GetString(player, "summonerName");
                var riotIdFull = GetString(player, "riotId"); // e.g. "No LAAG#EUW"
                var teamId = player.ContainsKey("team") ? player["team"] : null;
                var side = NormalizeTeam(teamId);

                if (!string.IsNullOrEmpty(side))
                {
                    // Match Python's behavior but be more robust:
                    // - index by riotIdGameName ("No LAAG")
                    // - also index by summonerName ("Ekko Bot", "Smolder Bot", etc.)
                    // - and by full riotId if present
                    if (!string.IsNullOrEmpty(riotIdGameName))
                    {
                        var key = riotIdGameName.ToLower();
                        if (!index.ContainsKey(key))
                            index[key] = side;
                    }

                    if (!string.IsNullOrEmpty(summonerName))
                    {
                        var key = summonerName.ToLower();
                        if (!index.ContainsKey(key))
                            index[key] = side;
                    }

                    if (!string.IsNullOrEmpty(riotIdFull))
                    {
                        var key = riotIdFull.ToLower();
                        if (!index.ContainsKey(key))
                            index[key] = side;
                    }
                }
            }

            return index;
        }

        private static Dictionary<string, object>? FindAllPlayerEntry(Dictionary<string, object> raw, Dictionary<string, object> activePlayer)
        {
            var allPlayers = GetList<Dictionary<string, object>>(raw, "allPlayers") ?? new List<Dictionary<string, object>>();
            var activeRiotId = GetString(activePlayer, "riotIdGameName");
            var activeSummoner = GetString(activePlayer, "summonerName");

            foreach (var player in allPlayers)
            {
                if (!string.IsNullOrEmpty(activeRiotId) && GetString(player, "riotIdGameName") == activeRiotId)
                    return player;
                if (!string.IsNullOrEmpty(activeSummoner) && GetString(player, "summonerName") == activeSummoner)
                    return player;
            }

            return null;
        }

        private static string? NormalizeTeam(object? value)
        {
            if (value == null) return null;

            // Handle JsonElement (from System.Text.Json deserialization)
            if (value is JsonElement jsonElement)
            {
                if (jsonElement.ValueKind == JsonValueKind.Number)
                {
                    var teamId = jsonElement.GetInt32();
                    return TeamIds.GetValueOrDefault(teamId);
                }
                if (jsonElement.ValueKind == JsonValueKind.String)
                {
                    var teamName = jsonElement.GetString()?.ToLower();
                    if (teamName != null)
                        return TeamNameMap.GetValueOrDefault(teamName);
                }
            }

            if (value is int teamIdInt)
                return TeamIds.GetValueOrDefault(teamIdInt);

            if (value is long teamIdLong)
                return TeamIds.GetValueOrDefault((int)teamIdLong);

            if (value is string teamNameStr)
                return TeamNameMap.GetValueOrDefault(teamNameStr.ToLower());

            return null;
        }

        private static Dictionary<string, object> DeriveObjectives(
            List<Dictionary<string, object>> events,
            Dictionary<string, string> riotidToSide)
        {
            // Internal strongly-typed containers
            var dragons = new Dictionary<string, List<Dictionary<string, object>>>
            {
                ["blue"] = new List<Dictionary<string, object>>(),
                ["red"] = new List<Dictionary<string, object>>()
            };
            var barons = new Dictionary<string, int> { ["blue"] = 0, ["red"] = 0 };
            var towers = new Dictionary<string, int> { ["blue"] = 0, ["red"] = 0 };
            var atakhan = new Dictionary<string, int> { ["blue"] = 0, ["red"] = 0 };
            var herald = new Dictionary<string, int> { ["blue"] = 0, ["red"] = 0 };
            var grubbies = new Dictionary<string, int> { ["blue"] = 0, ["red"] = 0 };

            foreach (var eventObj in events)
            {
                // Print raw event data to the debug console for inspection
                try
                {
                    var rawEventJson = JsonSerializer.Serialize(eventObj);
                    System.Diagnostics.Debug.WriteLine($"[DataProcessor][Event] {rawEventJson}");
                }
                catch
                {
                    // Ignore serialization issues for debug logging
                }

                var eventName = GetString(eventObj, "EventName");
                if (eventName == "DragonKill")
                {
                    var killerName = GetString(eventObj, "KillerName")?.ToLower() ?? "";
                    var killerTeamId = eventObj.ContainsKey("KillerTeamID") ? eventObj["KillerTeamID"] : null;
                    var killerTeam = NormalizeTeam(killerTeamId);
                    var side = riotidToSide.ContainsKey(killerName) ? riotidToSide[killerName] : killerTeam;

                    if (!string.IsNullOrEmpty(side))
                    {
                        dragons[side].Add(new Dictionary<string, object>
                        {
                            ["type"] = GetString(eventObj, "DragonType") ?? "",
                            ["at"] = GetDouble(eventObj, "EventTime"),
                            ["killer"] = GetString(eventObj, "KillerName") ?? ""
                        });
                    }
                }
                else if (eventName == "BaronKill")
                {
                    var killerName = GetString(eventObj, "KillerName")?.ToLower() ?? "";
                    var killerTeamId = eventObj.ContainsKey("KillerTeamID") ? eventObj["KillerTeamID"] : null;
                    var killerTeam = NormalizeTeam(killerTeamId);
                    var side = riotidToSide.ContainsKey(killerName) ? riotidToSide[killerName] : killerTeam;

                    if (!string.IsNullOrEmpty(side))
                    {
                        barons[side]++;
                    }
                }
                else if (eventName == "AtakhanKill")
                {
                    var killerName = GetString(eventObj, "KillerName")?.ToLower() ?? "";
                    var killerTeamId = eventObj.ContainsKey("KillerTeamID") ? eventObj["KillerTeamID"] : null;
                    var killerTeam = NormalizeTeam(killerTeamId);
                    var side = riotidToSide.ContainsKey(killerName) ? riotidToSide[killerName] : killerTeam;

                    if (!string.IsNullOrEmpty(side))
                    {
                        atakhan[side]++;
                    }
                }
                else if (eventName == "HeraldKill")
                {
                    var killerName = GetString(eventObj, "KillerName")?.ToLower() ?? "";
                    var killerTeamId = eventObj.ContainsKey("KillerTeamID") ? eventObj["KillerTeamID"] : null;
                    var killerTeam = NormalizeTeam(killerTeamId);
                    var side = riotidToSide.ContainsKey(killerName) ? riotidToSide[killerName] : killerTeam;

                    if (!string.IsNullOrEmpty(side))
                    {
                        herald[side]++;
                    }
                }
                else if (eventName == "HordeKill")
                {
                    var killerName = GetString(eventObj, "KillerName")?.ToLower() ?? "";
                    var killerTeamId = eventObj.ContainsKey("KillerTeamID") ? eventObj["KillerTeamID"] : null;
                    var killerTeam = NormalizeTeam(killerTeamId);
                    var side = riotidToSide.ContainsKey(killerName) ? riotidToSide[killerName] : killerTeam;

                    if (!string.IsNullOrEmpty(side))
                    {
                        grubbies[side]++;
                    }
                }
                else if (eventName == "TurretKilled")
                {
                    var turretName = GetString(eventObj, "TurretKilled")?.ToLower() ?? "";
                    if (turretName.Contains("order"))
                        towers["red"]++;
                    else if (turretName.Contains("chaos"))
                        towers["blue"]++;
                }
            }

            System.Diagnostics.Debug.WriteLine(
                $"[DataProcessor] Objectives - Dragons: blue={dragons["blue"].Count}, red={dragons["red"].Count}, " +
                $"Barons: blue={barons["blue"]}, red={barons["red"]}, Towers: blue={towers["blue"]}, red={towers["red"]}, " +
                $"Atakhan: blue={atakhan["blue"]}, red={atakhan["red"]}, Herald: blue={herald["blue"]}, red={herald["red"]}, " +
                $"Grubbies: blue={grubbies["blue"]}, red={grubbies["red"]}");

            // Shape the return value exactly how ScoreboardState.MergeObjectives expects:
            // - "dragon": Dictionary<string, object> with side -> List<object> (each entry is Dictionary<string, object>)
            // - "baron":  Dictionary<string, object> with side -> int
            // - "tower":  Dictionary<string, object> with side -> int

            var dragonObj = new Dictionary<string, object>
            {
                ["blue"] = dragons["blue"].Cast<object>().ToList(),
                ["red"] = dragons["red"].Cast<object>().ToList()
            };

            var baronObj = new Dictionary<string, object>
            {
                ["blue"] = barons["blue"],
                ["red"] = barons["red"]
            };

            var towerObj = new Dictionary<string, object>
            {
                ["blue"] = towers["blue"],
                ["red"] = towers["red"]
            };

            var atakhanObj = new Dictionary<string, object>
            {
                ["blue"] = atakhan["blue"],
                ["red"] = atakhan["red"]
            };

            var heraldObj = new Dictionary<string, object>
            {
                ["blue"] = herald["blue"],
                ["red"] = herald["red"]
            };

            var grubbiesObj = new Dictionary<string, object>
            {
                ["blue"] = grubbies["blue"],
                ["red"] = grubbies["red"]
            };

            return new Dictionary<string, object>
            {
                ["dragon"] = dragonObj,
                ["baron"] = baronObj,
                ["tower"] = towerObj,
                ["atakhan"] = atakhanObj,
                ["herald"] = heraldObj,
                ["grubbies"] = grubbiesObj
            };
        }

        private static int GetItemGold(string itemName)
        {
            return ItemImageLoader.GetItemGold(itemName);
        }

        // Helper methods to safely extract values from dictionaries
        private static Dictionary<string, object>? GetDictionary(Dictionary<string, object> dict, string key)
        {
            if (dict.ContainsKey(key) && dict[key] is Dictionary<string, object> result)
                return result;
            if (dict.ContainsKey(key) && dict[key] is JsonElement jsonElement && jsonElement.ValueKind == JsonValueKind.Object)
            {
                return JsonSerializer.Deserialize<Dictionary<string, object>>(jsonElement.GetRawText());
            }
            return null;
        }

        private static List<T>? GetList<T>(Dictionary<string, object> dict, string key) where T : class
        {
            if (!dict.ContainsKey(key)) return null;

            var value = dict[key];
            if (value is List<T> list)
                return list;

            if (value is JsonElement jsonElement && jsonElement.ValueKind == JsonValueKind.Array)
            {
                return JsonSerializer.Deserialize<List<T>>(jsonElement.GetRawText());
            }

            if (value is System.Collections.IEnumerable enumerable)
            {
                var result = new List<T>();
                foreach (var item in enumerable)
                {
                    if (item is T tItem)
                        result.Add(tItem);
                    else if (item is JsonElement itemElement)
                    {
                        var deserialized = JsonSerializer.Deserialize<T>(itemElement.GetRawText());
                        if (deserialized != null)
                            result.Add(deserialized);
                    }
                }
                return result;
            }

            return null;
        }

        private static string? GetString(Dictionary<string, object> dict, string key)
        {
            if (!dict.ContainsKey(key)) return null;
            var value = dict[key];
            if (value is string str) return str;
            if (value is JsonElement jsonElement && jsonElement.ValueKind == JsonValueKind.String)
                return jsonElement.GetString();
            return value?.ToString();
        }

        private static int GetInt(Dictionary<string, object> dict, string key)
        {
            if (!dict.ContainsKey(key)) return 0;
            var value = dict[key];
            if (value == null) return 0;
            
            if (value is int i) return i;
            if (value is long l) return (int)l;
            if (value is double d) return (int)d;
            if (value is float f) return (int)f;
            
            if (value is JsonElement jsonElement)
            {
                try
                {
                    if (jsonElement.ValueKind == JsonValueKind.Number)
                    {
                        // Try int32 first
                        if (jsonElement.TryGetInt32(out var intVal))
                            return intVal;
                        // Try int64 and cast
                        if (jsonElement.TryGetInt64(out var longVal))
                            return (int)longVal;
                        // Try double and cast
                        if (jsonElement.TryGetDouble(out var doubleVal))
                            return (int)doubleVal;
                    }
                    else if (jsonElement.ValueKind == JsonValueKind.String)
                    {
                        // Try parsing string
                        if (int.TryParse(jsonElement.GetString(), out var parsed))
                            return parsed;
                    }
                }
                catch
                {
                    // Ignore errors and fall through to string parsing
                }
            }
            
            // Fallback to string parsing
            if (int.TryParse(value.ToString(), out var result))
                return result;
            
            return 0;
        }

        private static double GetDouble(Dictionary<string, object> dict, string key)
        {
            if (!dict.ContainsKey(key)) return 0.0;
            var value = dict[key];
            if (value == null) return 0.0;
            
            if (value is double d) return d;
            if (value is float f) return f;
            if (value is int i) return i;
            if (value is long l) return l;
            
            if (value is JsonElement jsonElement)
            {
                try
                {
                    if (jsonElement.ValueKind == JsonValueKind.Number)
                    {
                        if (jsonElement.TryGetDouble(out var doubleVal))
                            return doubleVal;
                        if (jsonElement.TryGetInt64(out var longVal))
                            return longVal;
                        if (jsonElement.TryGetInt32(out var intVal))
                            return intVal;
                    }
                    else if (jsonElement.ValueKind == JsonValueKind.String)
                    {
                        if (double.TryParse(jsonElement.GetString(), out var parsed))
                            return parsed;
                    }
                }
                catch
                {
                    // Ignore errors and fall through to string parsing
                }
            }
            
            // Fallback to string parsing
            if (double.TryParse(value.ToString(), out var result))
                return result;
            
            return 0.0;
        }
    }
}

