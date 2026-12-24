using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Deck.Core.Apps;

namespace Deck.App.Platform;

/// <summary>Keeps secrets in Windows Credential Manager, under "prefix:app:key".</summary>
public sealed class CredentialStore(string prefix) : ISecretStore
{
    private const int Generic = 1;
    private const int KeepOnThisPc = 2;
    private const int NotFound = 1168;

    public string? Get(string appId, string key)
    {
        if (!CredRead(Name(appId, key), Generic, 0, out var pointer))
            return Marshal.GetLastPInvokeError() == NotFound ? null : throw new Win32Exception();
        try
        {
            var found = Marshal.PtrToStructure<Credential>(pointer);
            var bytes = new byte[found.BlobSize];
            if (bytes.Length > 0)
                Marshal.Copy(found.Blob, bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public void Set(string appId, string key, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new Credential
            {
                Type = Generic,
                TargetName = Name(appId, key),
                BlobSize = bytes.Length,
                Blob = blob,
                Persist = KeepOnThisPc,
                UserName = appId,
            };
            if (!CredWrite(ref credential, 0))
                throw new Win32Exception();
        }
        finally
        {
            Marshal.FreeHGlobal(blob);
        }
    }

    public void Delete(string appId, string key)
    {
        if (!CredDelete(Name(appId, key), Generic, 0) && Marshal.GetLastPInvokeError() != NotFound)
            throw new Win32Exception();
    }

    private string Name(string appId, string key) => $"{prefix}:{appId}:{key}";

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, int flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, int type, int flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public int BlobSize;
        public IntPtr Blob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }
}
