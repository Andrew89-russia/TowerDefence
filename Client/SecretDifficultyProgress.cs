using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using EFT;

namespace TowerDefence;

internal static class SecretDifficultyProgress
{
    internal const string Id = "impossible";

    private static string ProgressPath(string profileId)
    {
        using var sha = SHA256.Create();
        string name = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(profileId))).Replace("-", "");
        return Path.Combine(Path.GetDirectoryName(typeof(TowerDefencePlugin).Assembly.Location)!,
            "Progress", name + ".very_hard");
    }

    internal static bool IsUnlockedForCurrentProfile()
    {
        try
        {
            if (!TarkovApplication.Exist(out var app)) return false;
            return IsUnlocked(app.Session?.Profile?.Id);
        }
        catch (Exception ex)
        {
            Log("PROFILE_READ_ERROR: " + ex);
            return false;
        }
    }

    internal static bool IsUnlocked(string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return false;
        try
        {
            string path = ProgressPath(profileId!);
            if (!File.Exists(path)) return false;
            string marker = File.ReadAllText(path);
            // Older local builds stored the profile ID directly.
            return marker == "TD1:" + Path.GetFileNameWithoutExtension(path) || marker == profileId;
        }
        catch (Exception ex)
        {
            Log("PROGRESS_READ_ERROR: " + ex);
            return false;
        }
    }

    internal static void Unlock(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return;
        if (IsUnlocked(profileId)) return;
        string? temporary = null;
        try
        {
            string path = ProgressPath(profileId);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, "TD1:" + Path.GetFileNameWithoutExtension(path));
            // Publish only a fully written record. Recover an invalid old record for this profile.
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
            Log("UNLOCKED: difficulty=" + Id);
        }
        catch (Exception ex)
        {
            Log("PROGRESS_WRITE_ERROR: " + ex);
        }
        finally
        {
            if (temporary != null && File.Exists(temporary))
                try { File.Delete(temporary); } catch (Exception ex) { Log("TEMP_CLEANUP_ERROR: " + ex); }
        }
    }

    private static void Log(string message) => TowerDefencePlugin.Logger.LogInfo("[TD Secret] " + message);
}
