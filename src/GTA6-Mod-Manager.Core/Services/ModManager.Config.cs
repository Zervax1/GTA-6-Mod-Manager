using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Gta6ModManager.Core.Infrastructure;
using Gta6ModManager.Core.Models;

namespace Gta6ModManager.Core.Services;

// A configuration file as it is now (the runner's copy while the mod is enabled), ready for editing.
public sealed record ConfigDocument(string Path, string Text, bool HasBom, bool UsesCrlf, bool DiffersFromOriginal);

// Editing a mod's configuration files in place. The manager's stored copy stays as the original, so an edited file
// can be reset, and updates carry the edit forward (see SwitchRevision).
public sealed partial class ModManager
{
    private const long MaxConfigBytes = 1024 * 1024;

    public static bool IsEditableConfig(string installedName) => IsConfiguration(installedName);

    public ConfigDocument ReadConfigFile(string modId, string installedName, ModLocation location)
    {
        var (mod, file) = FindConfigFile(modId, installedName, location);
        var path = ConfigLivePath(mod, file);

        var info = new FileInfo(path);
        if (!info.Exists)
            throw new FileNotFoundException($"'{file.InstalledName}' is missing. If antivirus removed it, restore it or re-add the mod.", path);
        if (info.Length > MaxConfigBytes)
            throw new InvalidDataException($"'{file.InstalledName}' is larger than {MaxConfigBytes / 1024 / 1024} MB, too big to edit here.");

        var bytes = File.ReadAllBytes(path);
        if (Array.IndexOf(bytes, (byte)0) >= 0)
            throw new InvalidDataException($"'{file.InstalledName}' isn't a text file.");

        var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException($"'{file.InstalledName}' isn't UTF-8 text, so it can't be edited here.");
        }

        var differs = !SamePath(path, file.StoredPath) && File.Exists(file.StoredPath) &&
                      ComputeSha256(path) != ComputeSha256(file.StoredPath);
        return new ConfigDocument(path, text.Replace("\r\n", "\n"), hasBom, text.Contains("\r\n"), differs);
    }

    // Returns a problem with the file's syntax, or null. A warning only: some mods read loose formats.
    public static string? CheckConfigSyntax(string installedName, string text)
    {
        try
        {
            switch (System.IO.Path.GetExtension(installedName).ToLowerInvariant())
            {
                case ".json":
                    using (JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }))
                    { }
                    break;
                case ".xml":
                    XDocument.Parse(text);
                    break;
            }
        }
        catch (Exception ex) when (ex is JsonException or System.Xml.XmlException)
        {
            return ex.Message;
        }

        return null;
    }

    public void SaveConfigFile(string modId, string installedName, ModLocation location, string text, ConfigDocument original)
    {
        var (mod, file) = FindConfigFile(modId, installedName, location);
        var path = ConfigLivePath(mod, file);

        var normalized = text.Replace("\r\n", "\n");
        if (original.UsesCrlf)
            normalized = normalized.Replace("\n", "\r\n");

        var body = new UTF8Encoding(false).GetBytes(normalized);
        if (body.Length > MaxConfigBytes)
            throw new InvalidDataException($"The file would be larger than {MaxConfigBytes / 1024 / 1024} MB.");
        var bytes = original.HasBom ? new byte[] { 0xEF, 0xBB, 0xBF }.Concat(body).ToArray() : body;

        // Written beside the target and moved over it, so a failed write can't leave half a file in the runner.
        var temp = path + ".gta6mm-edit";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }

        file.Customized = true;
        Log.Info($"Edited '{file.InstalledName}' of '{mod.Name}' ({mod.Id}).");
    }

    // Puts the original (stored) copy back over the edited one.
    public void ResetConfigFile(string modId, string installedName, ModLocation location)
    {
        var (mod, file) = FindConfigFile(modId, installedName, location);
        var path = ConfigLivePath(mod, file);
        if (!File.Exists(file.StoredPath))
            throw new FileNotFoundException($"The original of '{file.InstalledName}' is missing.", file.StoredPath);

        if (!SamePath(path, file.StoredPath))
            File.Copy(file.StoredPath, path, overwrite: true);
        file.Customized = false;
        Log.Info($"Reset '{file.InstalledName}' of '{mod.Name}' ({mod.Id}) to its original.");
    }

    private (ModEntry Mod, ModFile File) FindConfigFile(string modId, string installedName, ModLocation location)
    {
        var mod = GetMod(modId);
        if (mod.ManagedByInstaller)
            throw new InvalidOperationException($"'{mod.Name}' was installed by its own installer, so its files can't be edited here.");

        var file = mod.Files.FirstOrDefault(f => FileLocation(mod, f) == location &&
                       string.Equals(f.InstalledName, installedName, StringComparison.OrdinalIgnoreCase))
                   ?? throw new KeyNotFoundException($"'{installedName}' isn't part of '{mod.Name}'.");
        if (!IsConfiguration(file.InstalledName))
            throw new InvalidOperationException($"'{file.InstalledName}' isn't a configuration file.");
        return (mod, file);
    }

    // The runner's copy while the mod is enabled, the .disabled copy while it's off, else the stored copy.
    private string ConfigLivePath(ModEntry mod, ModFile file)
    {
        var location = FileLocation(mod, file);
        if (IsRunnerConfigured)
        {
            var path = mod.Enabled
                ? PathGuard.CombineRelative(PreviewDirectory(Current.RunnerDirectory!, location), file.InstalledName)
                : DisabledPath(location, file.InstalledName);
            if (path is not null && File.Exists(path))
                return path;
        }

        if (!PathGuard.IsInside(GetManagedModsDir(), file.StoredPath))
            throw new InvalidOperationException($"'{file.InstalledName}' isn't stored in the manager's folder; remove and re-add the mod.");
        return file.StoredPath;
    }

    // A path the user typed may not parse; it then only matches itself.
    private static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.Ordinal);
        }
    }
}
