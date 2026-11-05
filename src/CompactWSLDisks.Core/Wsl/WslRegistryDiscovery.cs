using System;
using System.Collections.Generic;
using System.Linq;
using CompactWSLDisks.Core;
using CompactWSLDisks.Util;
using Microsoft.Win32;

namespace CompactWSLDisks.Wsl;

/// <summary>
/// Finds WSL distributions by reading the Lxss registry key. WSL stores every
/// registered distribution under
/// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Lxss\{guid}</c> with the
/// values DistributionName, BasePath, Version and (newer builds) VhdFileName.
/// </summary>
internal static class WslRegistryDiscovery
{
    internal const string LxssSubKey = @"Software\Microsoft\Windows\CurrentVersion\Lxss";
    private const string DefaultVhdFileName = "ext4.vhdx";

    public static IReadOnlyList<WslDistribution> Discover(bool allUsers, Logger log)
    {
        var result = new List<WslDistribution>();

        using (RegistryKey? hkcu = Registry.CurrentUser.OpenSubKey(LxssSubKey, writable: false))
        {
            if (hkcu == null)
            {
                log.Debug("HKCU\\...\\Lxss nicht vorhanden – für diesen Benutzer ist kein WSL registriert.");
            }
            else
            {
                ReadHive(hkcu, "HKCU", result, log);
            }
        }

        if (allUsers)
        {
            foreach (string sid in SafeGetSubKeyNames(Registry.Users))
            {
                if (sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase) || sid.Equals(".DEFAULT", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    using RegistryKey? key = Registry.Users.OpenSubKey(sid + "\\" + LxssSubKey, writable: false);
                    if (key != null)
                    {
                        ReadHive(key, "HKU\\" + sid, result, log);
                    }
                }
                catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException)
                {
                    log.Debug($"Kein Zugriff auf HKU\\{sid}: {ex.Message}");
                }
            }
        }

        return result;
    }

    private static void ReadHive(RegistryKey lxss, string owner, List<WslDistribution> result, Logger log)
    {
        string? defaultId = lxss.GetValue("DefaultDistribution") as string;

        foreach (string subKeyName in SafeGetSubKeyNames(lxss))
        {
            if (!Guid.TryParse(subKeyName, out Guid id))
            {
                continue;
            }

            if (result.Any(d => d.Id == id))
            {
                continue; // same registration seen through another hive (HKCU is also in HKU)
            }

            using RegistryKey? key = lxss.OpenSubKey(subKeyName, writable: false);
            if (key == null)
            {
                continue;
            }

            string? name = key.GetValue("DistributionName") as string;
            string? basePath = key.GetValue("BasePath") as string;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(basePath))
            {
                log.Debug($"{owner}\\Lxss\\{subKeyName}: unvollständige Registrierung (Name/BasePath fehlt) – übersprungen.");
                continue;
            }

            int version = ReadInt(key, "Version", 1);
            int state = ReadInt(key, "State", 1);
            string vhdFileName = key.GetValue("VhdFileName") as string ?? DefaultVhdFileName;
            bool isDefault = defaultId != null && Guid.TryParse(defaultId, out Guid defGuid) && defGuid == id;

            var distro = new WslDistribution(id, name!, PathUtil.NormalizeRegistryPath(basePath!), version, vhdFileName, isDefault, owner, state);
            log.Debug($"Gefunden: {distro} BasePath={distro.BasePath} Vhd={distro.VhdFileName} State={state} Default={isDefault}");
            result.Add(distro);
        }
    }

    private static int ReadInt(RegistryKey key, string name, int fallback)
    {
        object? value = key.GetValue(name);
        return value switch
        {
            int i => i,
            long l => (int)l,
            string s when int.TryParse(s, out int parsed) => parsed,
            _ => fallback,
        };
    }

    private static string[] SafeGetSubKeyNames(RegistryKey key)
    {
        try
        {
            return key.GetSubKeyNames();
        }
        catch (Exception)
        {
            return Array.Empty<string>();
        }
    }
}
