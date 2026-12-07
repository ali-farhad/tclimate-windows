using System.Security.Cryptography;
using System.Text.Json;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;
using Windows.Storage;

internal static class Account
{
    private static string Pathname => Path.Combine(ApplicationData.Current.LocalFolder.Path, "tcl-account.dat");

    internal static async Task<(Login Login, string Revision)?> Read()
    {
        byte[] encrypted;
        try { encrypted = await File.ReadAllBytesAsync(Pathname); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }

        var decrypted = await new DataProtectionProvider().UnprotectAsync(CryptographicBuffer.CreateFromByteArray(encrypted));
        CryptographicBuffer.CopyToByteArray(decrypted, out var data);
        try
        {
            var login = JsonSerializer.Deserialize<Login>(data) ?? throw new TclError("Sign in again to restore your TCL account.");
            return (login, Convert.ToHexString(SHA256.HashData(encrypted)));
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    internal static async Task Save(Login login)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(login);
        try
        {
            var encrypted = await new DataProtectionProvider("LOCAL=user").ProtectAsync(CryptographicBuffer.CreateFromByteArray(data));
            CryptographicBuffer.CopyToByteArray(encrypted, out var bytes);
            var temporary = Pathname + "." + Guid.NewGuid().ToString("N");
            try
            {
                await File.WriteAllBytesAsync(temporary, bytes);
                File.Move(temporary, Pathname, overwrite: true);
            }
            finally { File.Delete(temporary); }
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    internal static void SignOut() => File.Delete(Pathname);
}

internal sealed class AccountSession
{
    private Cloud? cloud;
    private string revision = "";
    internal readonly SemaphoreSlim Queue = new(1, 1);

    internal async Task<Cloud?> Get()
    {
        var saved = await Account.Read();
        if (saved is null)
        {
            revision = "";
            cloud = null;
            return null;
        }
        if (revision != saved.Value.Revision)
        {
            cloud = new Cloud(saved.Value.Login);
            revision = saved.Value.Revision;
        }
        return cloud;
    }
}
