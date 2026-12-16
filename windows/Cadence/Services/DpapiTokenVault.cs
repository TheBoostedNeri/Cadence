using System.Security.Cryptography;
using System.Text;
using Cadence.Core.Auth;

namespace Cadence.Services;

/// <summary>
/// Keeps the account's tokens in <paramref name="path"/>, encrypted with the Windows user's key
/// (DPAPI), so only this user on this PC can read them.
/// </summary>
public sealed class DpapiTokenVault(string path) : ITokenVault
{
    /// <summary>Ties the encrypted file to Cadence, so another app's DPAPI data can't be passed off as it.</summary>
    private static readonly byte[] Entropy = "Cadence Google account"u8.ToArray();

    public string? Load()
    {
        if (!File.Exists(path)) return null;
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser));
        }
        catch (CryptographicException)
        {
            // Written by another Windows user, or damaged: sign in again.
            return null;
        }
    }

    public void Save(string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var partial = path + ".part";
        File.WriteAllBytes(partial, ProtectedData.Protect(Encoding.UTF8.GetBytes(json), Entropy, DataProtectionScope.CurrentUser));
        File.Move(partial, path, overwrite: true);
    }

    public void Clear() => File.Delete(path);
}
