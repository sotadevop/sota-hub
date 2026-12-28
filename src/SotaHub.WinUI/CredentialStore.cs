using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using SotaHub.Core;

namespace SotaHub.WinUI;

/// <summary>
/// Keeps the GitHub sign-in in the Windows Credential Manager, encrypted for this Windows user. It shows up
/// there under "Generic Credentials" and stays on this computer.
/// </summary>
internal sealed class CredentialStore(string name) : ISecretStore
{
    public string? Read()
    {
        if (!NativeMethods.CredReadW(name, NativeMethods.CRED_TYPE_GENERIC, 0, out var found)) return null;
        try
        {
            var credential = Marshal.PtrToStructure<NativeMethods.Credential>(found);
            var bytes = new byte[credential.BlobSize];
            if (bytes.Length > 0) Marshal.Copy(credential.Blob, bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            NativeMethods.CredFree(found);
        }
    }

    public void Save(string secret)
    {
        var bytes = Encoding.UTF8.GetBytes(secret);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new NativeMethods.Credential
            {
                Type = NativeMethods.CRED_TYPE_GENERIC,
                TargetName = name,
                UserName = "GitHub",
                BlobSize = bytes.Length,
                Blob = blob,
                Persist = NativeMethods.CRED_PERSIST_LOCAL_MACHINE,
            };
            if (!NativeMethods.CredWriteW(credential, 0))
            {
                throw new HubException($"Windows couldn't save the sign-in: {new Win32Exception().Message}");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(blob);
        }
    }

    // Nothing to delete is fine too.
    public void Delete() => NativeMethods.CredDeleteW(name, NativeMethods.CRED_TYPE_GENERIC, 0);
}
