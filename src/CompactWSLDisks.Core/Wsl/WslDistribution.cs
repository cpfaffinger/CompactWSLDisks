using System;

namespace CompactWSLDisks.Wsl;

/// <summary>A WSL distribution as registered under HKxx\...\Lxss\{guid}.</summary>
internal sealed class WslDistribution
{
    public WslDistribution(Guid id, string name, string basePath, int version, string vhdFileName, bool isDefault, string registryOwner, int state)
    {
        Id = id;
        Name = name;
        BasePath = basePath;
        Version = version;
        VhdFileName = vhdFileName;
        IsDefault = isDefault;
        RegistryOwner = registryOwner;
        State = state;
    }

    public Guid Id { get; }

    public string Name { get; }

    /// <summary>Normalized base path (without \\?\ prefix).</summary>
    public string BasePath { get; }

    /// <summary>1 = WSL 1 (no VHDX), 2 = WSL 2.</summary>
    public int Version { get; }

    /// <summary>File name of the virtual disk inside BasePath (default ext4.vhdx).</summary>
    public string VhdFileName { get; }

    public bool IsDefault { get; }

    /// <summary>"HKCU" or "HKU\{SID}" – where the registration was found.</summary>
    public string RegistryOwner { get; }

    /// <summary>Registry "State" value: 1 = installed; other values mean installing/uninstalling.</summary>
    public int State { get; }

    public bool IsInstalled => State == 1;

    public string? VhdxPath => Version >= 2 ? System.IO.Path.Combine(BasePath, VhdFileName) : null;

    public override string ToString() => $"{Name} (v{Version}, {RegistryOwner})";
}
