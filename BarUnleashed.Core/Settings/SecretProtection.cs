// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace BarUnleashed.Core.Settings;

/// <summary>Encrypts secrets (API tokens, access keys) for storage in the settings file.</summary>
public interface ISecretProtector
{
    /// <summary>False when this protector cannot store secrets; <see cref="Protect"/> then throws.</summary>
    bool IsAvailable { get; }

    /// <summary>Short identifier written next to protected values, so a file moved to another system is recognised.</summary>
    string Scheme { get; }

    byte[] Protect(byte[] plaintext);
    byte[] Unprotect(byte[] protectedData);
}

public sealed class SecretProtectionUnavailableException(string message) : InvalidOperationException(message);

/// <summary>Windows DPAPI, current user scope.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = "BarUnleashed.Core.Settings.v1"u8.ToArray();

    public bool IsAvailable => OperatingSystem.IsWindows();
    public string Scheme => "dpapi-user";

    public byte[] Protect(byte[] plaintext) => ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] protectedData) => ProtectedData.Unprotect(protectedData, Entropy, DataProtectionScope.CurrentUser);
}

/// <summary>
/// Fallback for systems without DPAPI. It refuses to store secrets instead of writing them in clear text.
/// </summary>
public sealed class PlaintextRefusingSecretProtector : ISecretProtector
{
    public bool IsAvailable => false;
    public string Scheme => "none";

    public byte[] Protect(byte[] plaintext) =>
        throw new SecretProtectionUnavailableException("No secret protection is available on this platform; tokens are not stored in clear text.");

    public byte[] Unprotect(byte[] protectedData) =>
        throw new SecretProtectionUnavailableException("No secret protection is available on this platform.");
}

public static class SecretProtectors
{
    /// <summary>DPAPI on Windows, otherwise the refusing fallback.</summary>
    public static ISecretProtector CreateDefault() =>
        OperatingSystem.IsWindows() ? new DpapiSecretProtector() : new PlaintextRefusingSecretProtector();
}
