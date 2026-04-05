using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace DefendrAntiCheatBackend.Server
{
    public static class ItemImageLoader
    {
        private const string DefaultDDragonVersion = "16.7.1"; 
        private const string DDragonVersionsUrl = "https://ddragon.leagueoflegends.com/api/versions.json";
        private const string DDragonItemJson = "ddragon_items.json";
        private static readonly HttpClient VersionHttpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(5)
        };

        private static Dictionary<string, string>? _itemImageMap;
        private static Dictionary<string, int>? _itemGoldMap;
        private static string? _dDragonVersion;
        private static string? _dDragonItemImageBase;
        private static readonly object _lock = new();

        public static Dictionary<string, string> LoadItemImages()
        {
            if (_itemImageMap != null)
                return _itemImageMap;

            lock (_lock)
            {
                if (_itemImageMap != null)
                    return _itemImageMap;

                _itemImageMap = new Dictionary<string, string>();

                try
                {
                    var imageBaseUrl = GetDDragonItemImageBase();
                    var jsonContent = LoadItemDataJson();
                    if (string.IsNullOrWhiteSpace(jsonContent))
                    {
                        return _itemImageMap;
                    }

                    var data = JsonSerializer.Deserialize<Dictionary<string, object>>(jsonContent);

                    _itemGoldMap = new Dictionary<string, int>();

                    if (data != null && data.ContainsKey("data"))
                    {
                        var itemsData = data["data"];

                        if (itemsData is JsonElement itemsElement && itemsElement.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var item in itemsElement.EnumerateObject())
                            {
                                string? name = null;
                                string? imageFull = null;
                                var goldTotal = 0;

                                if (item.Value.TryGetProperty("name", out var nameProp))
                                {
                                    name = nameProp.GetString();
                                }

                                if (item.Value.TryGetProperty("image", out var imageProp) &&
                                    imageProp.TryGetProperty("full", out var fullProp))
                                {
                                    imageFull = fullProp.GetString();
                                }

                                if (item.Value.TryGetProperty("gold", out var goldProp) &&
                                    goldProp.TryGetProperty("total", out var totalProp))
                                {
                                    goldTotal = totalProp.GetInt32();
                                }

                                if (!string.IsNullOrEmpty(name))
                                {
                                    if (!string.IsNullOrEmpty(imageFull))
                                    {
                                        _itemImageMap[name] = $"{imageBaseUrl}/{imageFull}";
                                    }

                                    _itemGoldMap[name] = goldTotal;
                                }
                            }
                        }
                    }

                    System.Diagnostics.Debug.WriteLine($"[ItemImageLoader] Loaded {_itemImageMap.Count} item images, {_itemGoldMap.Count} gold values");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[ItemImageLoader] Error loading data: {ex.Message}");
                    _itemGoldMap = new Dictionary<string, int>();
                }
            }

            return _itemImageMap;
        }

        public static Dictionary<string, object> GetItemImagesResponse()
        {
            var itemMap = LoadItemImages();

            return new Dictionary<string, object>
            {
                ["base_url"] = GetDDragonItemImageBase(),
                ["version"] = GetDDragonVersion(),
                ["items"] = itemMap
            };
        }

        public static int GetItemGold(string itemName)
        {
            if (string.IsNullOrEmpty(itemName))
                return 0;

            LoadItemImages();

            if (_itemGoldMap != null && _itemGoldMap.TryGetValue(itemName, out var gold))
                return gold;

            return 0;
        }

        private static void LoadItemGold(Dictionary<string, object> data)
        {
            if (_itemGoldMap != null)
                return;

            _itemGoldMap = new Dictionary<string, int>();

            if (!data.ContainsKey("data"))
                return;

            var itemsData = data["data"];
            if (itemsData is JsonElement itemsElement && itemsElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var item in itemsElement.EnumerateObject())
                {
                    if (item.Value.TryGetProperty("name", out var nameProp) &&
                        item.Value.TryGetProperty("gold", out var goldProp))
                    {
                        var name = nameProp.GetString();
                        if (!string.IsNullOrEmpty(name) && goldProp.TryGetProperty("total", out var totalProp))
                        {
                            _itemGoldMap[name] = totalProp.GetInt32();
                        }
                    }
                }
            }

            System.Diagnostics.Debug.WriteLine($"[ItemImageLoader] Loaded {_itemGoldMap.Count} item gold values");
        }

        private static string GetDDragonVersion()
        {
            if (!string.IsNullOrWhiteSpace(_dDragonVersion))
                return _dDragonVersion;

            lock (_lock)
            {
                if (!string.IsNullOrWhiteSpace(_dDragonVersion))
                    return _dDragonVersion;

                try
                {
                    var json = VersionHttpClient.GetStringAsync(DDragonVersionsUrl).GetAwaiter().GetResult();
                    var versions = JsonSerializer.Deserialize<List<string>>(json);
                    var latestVersion = versions?.Find(version => !string.IsNullOrWhiteSpace(version));
                    _dDragonVersion = string.IsNullOrWhiteSpace(latestVersion) ? DefaultDDragonVersion : latestVersion;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[ItemImageLoader] Failed to resolve Data Dragon version: {ex.Message}");
                    _dDragonVersion = DefaultDDragonVersion;
                }

                _dDragonItemImageBase = $"https://ddragon.leagueoflegends.com/cdn/{_dDragonVersion}/img/item";
                return _dDragonVersion;
            }
        }

        private static string GetDDragonItemImageBase()
        {
            return _dDragonItemImageBase ?? $"https://ddragon.leagueoflegends.com/cdn/{GetDDragonVersion()}/img/item";
        }

        private static string? LoadItemDataJson()
        {
            try
            {
                var itemDataUrl = $"https://ddragon.leagueoflegends.com/cdn/{GetDDragonVersion()}/data/en_US/item.json";
                System.Diagnostics.Debug.WriteLine($"[ItemImageLoader] Loading Riot item data from: {itemDataUrl}");
                return VersionHttpClient.GetStringAsync(itemDataUrl).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[ItemImageLoader] Failed to download Riot item data: {ex.Message}");
            }

            var fallbackPath = FindLocalItemJsonPath();
            if (fallbackPath == null)
            {
                System.Diagnostics.Debug.WriteLine($"[ItemImageLoader] Warning: could not find fallback {DDragonItemJson}");
                return null;
            }

            System.Diagnostics.Debug.WriteLine($"[ItemImageLoader] Falling back to local item data: {fallbackPath}");
            return File.ReadAllText(fallbackPath);
        }

        private static string? FindLocalItemJsonPath()
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var candidates = new[]
            {
                Path.Combine(baseDir, DDragonItemJson),
                Path.Combine(baseDir, "Templates", DDragonItemJson),
                Path.Combine(Directory.GetParent(baseDir)?.Parent?.Parent?.Parent?.FullName ?? string.Empty, DDragonItemJson),
                Path.Combine(Directory.GetParent(baseDir)?.Parent?.Parent?.Parent?.Parent?.FullName ?? string.Empty, DDragonItemJson)
            };

            foreach (var candidate in candidates)
            {
                if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }
    }
}
