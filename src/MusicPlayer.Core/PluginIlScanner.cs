using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace MusicPlayer.Core;

/// <summary>
/// Static IL/metadata gate applied before a plugin is enabled. All diagnostics are ASCII English;
/// callers translate them into Chinese user messages.
/// </summary>
public static class PluginIlScanner
{
    private static readonly string[] ForbiddenNames =
    {
        "System.Net", "System.IO.File", "System.IO.FileInfo", "System.IO.Directory",
        "System.Diagnostics.Process", "System.Diagnostics.ProcessStartInfo",
        "System.Reflection.Emit", "DllImport", "Marshal", "Socket", "WebRequest", "HttpClient"
    };

    public static bool TryValidate(string dllPath, out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
        {
            reason = "plugin file not found";
            return false;
        }

        try
        {
            using var stream = File.OpenRead(dllPath);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                reason = "no managed metadata";
                return false;
            }

            System.Reflection.Metadata.MetadataReader reader = pe.GetMetadataReader();
            foreach (TypeReferenceHandle handle in reader.TypeReferences)
            {
                TypeReference type = reader.GetTypeReference(handle);
                string name = reader.GetString(type.Name);
                string ns = reader.GetString(type.Namespace);
                string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;
                if (IsForbidden(full))
                {
                    reason = "forbidden type reference: " + full;
                    return false;
                }
            }

            foreach (MemberReferenceHandle handle in reader.MemberReferences)
            {
                MemberReference member = reader.GetMemberReference(handle);
                string name = reader.GetString(member.Name);
                if (IsForbidden(name))
                {
                    reason = "forbidden member reference: " + name;
                    return false;
                }
            }

            foreach (MethodDefinitionHandle handle in reader.MethodDefinitions)
            {
                MethodDefinition method = reader.GetMethodDefinition(handle);
                if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0)
                {
                    reason = "P/Invoke is not allowed";
                    return false;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            reason = "metadata read failed: " + ex.GetType().Name;
            return false;
        }
    }

    private static bool IsForbidden(string value)
    {
        foreach (string forbidden in ForbiddenNames)
        {
            if (value.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
