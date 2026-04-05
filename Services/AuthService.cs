using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using DefendrAntiCheatBackend.Models;

namespace DefendrAntiCheatBackend.Services
{
    public class AuthService
    {
        private readonly string _storagePath;
        private readonly object _lock = new();
        private readonly Dictionary<string, UserAccount> _users = new(StringComparer.OrdinalIgnoreCase);
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true
        };

        public AuthService(string? storagePath = null)
        {
            _storagePath = storagePath ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "users.json");
            Load();
        }

        public (bool Success, string Error, UserAccount? Account) Register(string username, string password)
        {
            username = username.Trim();
            ValidateCredentials(username, password, out var validationError);
            if (!string.IsNullOrEmpty(validationError))
            {
                return (false, validationError, null);
            }

            lock (_lock)
            {
                if (_users.ContainsKey(username))
                {
                    return (false, "Username already exists.", null);
                }

                var saltBytes = RandomNumberGenerator.GetBytes(16);
                var salt = Convert.ToBase64String(saltBytes);
                var passwordHash = HashPassword(password, saltBytes);

                var account = new UserAccount
                {
                    Username = username,
                    PasswordHash = passwordHash,
                    Salt = salt,
                    ServerCode = GenerateUniqueServerCode(),
                    CreatedAt = DateTime.UtcNow
                };

                _users[username] = account;
                Persist();

                return (true, string.Empty, account);
            }
        }

        public UserAccount? Login(string username, string password)
        {
            username = username.Trim();

            lock (_lock)
            {
                if (!_users.TryGetValue(username, out var account))
                {
                    return null;
                }

                if (string.IsNullOrWhiteSpace(account.Salt) || string.IsNullOrWhiteSpace(account.PasswordHash))
                {
                    return null;
                }

                try
                {
                    var saltBytes = Convert.FromBase64String(account.Salt);
                    var computedHash = HashPassword(password, saltBytes);
                    return computedHash == account.PasswordHash ? account : null;
                }
                catch
                {
                    return null;
                }
            }
        }

        public bool IsServerCodeValid(string? code)
        {
            if (string.IsNullOrEmpty(code)) return false;

            lock (_lock)
            {
                return _users.Values.Any(u => string.Equals(u.ServerCode, code, StringComparison.OrdinalIgnoreCase));
            }
        }

        public UserAccount? GetUserByServerCode(string? code)
        {
            if (string.IsNullOrEmpty(code)) return null;

            lock (_lock)
            {
                return _users.Values.FirstOrDefault(u => string.Equals(u.ServerCode, code, StringComparison.OrdinalIgnoreCase));
            }
        }

        public static bool IsServerCodeFormatValid(string? code)
        {
            if (string.IsNullOrEmpty(code) || code.Length != 6) return false;
            return code.All(char.IsLetterOrDigit);
        }

        private void ValidateCredentials(string username, string password, out string error)
        {
            if (string.IsNullOrWhiteSpace(username))
            {
                error = "Username is required.";
                return;
            }

            if (username.Length < 3)
            {
                error = "Username must be at least 3 characters.";
                return;
            }

            if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
            {
                error = "Password must be at least 8 characters.";
                return;
            }

            error = string.Empty;
        }

        private void Load()
        {
            if (!File.Exists(_storagePath)) return;

            try
            {
                var json = File.ReadAllText(_storagePath);
                var entries = JsonSerializer.Deserialize<List<UserAccount>>(json, JsonOptions) ?? new List<UserAccount>();
                foreach (var account in entries)
                {
                    if (!string.IsNullOrWhiteSpace(account.Username))
                    {
                        _users[account.Username] = account;
                    }
                }
            }
            catch
            {
                // Ignore corrupt store and start clean
            }
        }

        private void Persist()
        {
            var payload = _users.Values.ToList();
            File.WriteAllText(_storagePath, JsonSerializer.Serialize(payload, JsonOptions));
        }

        private string GenerateUniqueServerCode()
        {
            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var buffer = new char[6];

            for (var attempt = 0; attempt < 100; attempt++)
            {
                for (var i = 0; i < buffer.Length; i++)
                {
                    buffer[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
                }

                var code = new string(buffer);
                if (!_users.Values.Any(u => string.Equals(u.ServerCode, code, StringComparison.OrdinalIgnoreCase)))
                {
                    return code;
                }
            }

            // In the unlikely event of collisions, append a timestamp-based suffix
            return $"S{DateTime.UtcNow.Ticks % 1_000_000:000000}";
        }

        private static string HashPassword(string password, byte[] saltBytes)
        {
            using var deriveBytes = new Rfc2898DeriveBytes(password, saltBytes, 100_000, HashAlgorithmName.SHA256);
            return Convert.ToBase64String(deriveBytes.GetBytes(32));
        }
    }
}


