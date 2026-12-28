# Saves a sign-in in the same place and form as SotaHub, see CredentialStore.cs and GitHubLogin.cs.
Add-Type -Namespace Test -Name Credentials -UsingNamespace System.Text -MemberDefinition @'
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct Credential {
    public int Flags; public int Type; public string TargetName; public string Comment; public long LastWritten;
    public int BlobSize; public IntPtr Blob; public int Persist; public int AttributeCount; public IntPtr Attributes;
    public string TargetAlias; public string UserName;
}
[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern bool CredWriteW(ref Credential credential, int flags);
[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern bool CredDeleteW(string name, int type, int flags);
[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
static extern bool CredReadW(string name, int type, int flags, out IntPtr credential);
[DllImport("advapi32.dll")]
static extern void CredFree(IntPtr credential);
public static bool Exists(string name) {
    if (!CredReadW(name, 1, 0, out var credential)) return false;
    CredFree(credential);
    return true;
}
public static bool Save(string name, string secret) {
    var bytes = Encoding.UTF8.GetBytes(secret);
    var blob = Marshal.AllocHGlobal(bytes.Length);
    try {
        Marshal.Copy(bytes, 0, blob, bytes.Length);
        var credential = new Credential { Type = 1, TargetName = name, UserName = "GitHub", BlobSize = bytes.Length, Blob = blob, Persist = 1 };
        return CredWriteW(ref credential, 0);
    } finally { Marshal.FreeHGlobal(blob); }
}
'@

# Without a sign-in, GitHub answers only 60 questions an hour, and every start of SotaHub asks about ten.
function Save-SignIn($token) {
    if (-not [Test.Credentials]::Save('SotaHub GitHub sign-in', (@{ Access = $token } | ConvertTo-Json -Compress))) { throw 'The sign-in could not be saved' }
}
