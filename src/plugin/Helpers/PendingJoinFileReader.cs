using System;
using System.IO;
using System.Text.Json;

namespace OmniBonk.Helpers
{
    internal static class PendingJoinFileReader
    {
        internal const string FileName = "OmniBonk.pending-join.json";

        internal static string GetPendingJoinFilePath()
        {
            var configDir = BepInEx.Paths.ConfigPath;
            if (string.IsNullOrWhiteSpace(configDir))
            {
                return string.Empty;
            }

            return Path.Combine(configDir, FileName);
        }

        internal static bool TryConsumePendingJoin(out string code)
        {
            code = string.Empty;

            var path = GetPendingJoinFilePath();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return false;
            }

            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (IOException)
            {
                // File may be in the middle of an atomic replace; retry on next poll tick.
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[pending-join] Failed reading '{path}': {ex.GetType().Name}: {ex.Message}");
                return false;
            }

            TryDeleteFile(path);

            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                string rawCode = null;
                DateTimeOffset? expiresAtUtc = null;

                foreach (var prop in root.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "code", StringComparison.OrdinalIgnoreCase)
                        && prop.Value.ValueKind == JsonValueKind.String)
                    {
                        rawCode = prop.Value.GetString();
                    }
                    else if (string.Equals(prop.Name, "expiresAtUtc", StringComparison.OrdinalIgnoreCase)
                        && prop.Value.ValueKind == JsonValueKind.String
                        && DateTimeOffset.TryParse(prop.Value.GetString(), out var parsedExpiry))
                    {
                        expiresAtUtc = parsedExpiry.ToUniversalTime();
                    }
                }

                if (string.IsNullOrWhiteSpace(rawCode))
                {
                    Plugin.Log.LogWarning("[pending-join] Pending-join file did not contain a code.");
                    return false;
                }

                if (!expiresAtUtc.HasValue || expiresAtUtc.Value <= DateTimeOffset.UtcNow)
                {
                    Plugin.Log.LogInfo($"[pending-join] Ignoring expired pending-join for code '{rawCode}'.");
                    return false;
                }

                code = rawCode.Trim().ToUpperInvariant();
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[pending-join] Invalid JSON in '{path}': {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[pending-join] Could not delete '{path}': {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}
