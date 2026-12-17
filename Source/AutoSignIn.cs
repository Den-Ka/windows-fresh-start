using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace WindowsFreshStart
{
    // Windows' own automatic sign-in, set up the way its netplwiz window does it, but with the password checked first:
    // netplwiz keeps any text it is given, and a wrong one only shows up as the PIN screen at the next start.
    // The password goes to the encrypted LSA secret DefaultPassword (where Winlogon reads it), never to a file or the registry.
    static class AutoSignIn
    {
        const string Winlogon = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";

        [StructLayout(LayoutKind.Sequential)]
        struct UnicodeString { public ushort Length; public ushort MaximumLength; public IntPtr Buffer; }

        [StructLayout(LayoutKind.Sequential)]
        struct ObjectAttributes { public int Length; public IntPtr RootDirectory; public IntPtr ObjectName; public uint Attributes; public IntPtr SecurityDescriptor; public IntPtr SecurityQualityOfService; }

        [DllImport("advapi32.dll")] static extern uint LsaOpenPolicy(IntPtr system, ref ObjectAttributes attributes, uint access, out IntPtr policy);
        [DllImport("advapi32.dll")] static extern uint LsaStorePrivateData(IntPtr policy, ref UnicodeString key, ref UnicodeString data);
        [DllImport("advapi32.dll")] static extern uint LsaClose(IntPtr policy);
        [DllImport("advapi32.dll")] static extern int LsaNtStatusToWinError(uint status);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool LogonUser(string user, string domain, string password, int type, int provider, out IntPtr token);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        // The e-mail of the Microsoft account the user signs in with, or null for a local or work account.
        internal static string Email()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\IdentityCRL\UserExtendedProperties"))
                return key == null ? null : key.GetSubKeyNames().FirstOrDefault(name => name.Contains("@"));
        }

        // The name and domain Winlogon should sign in with: a Microsoft account by its e-mail, any other by its own account name.
        internal static string[] Account()
        {
            string email = Email();
            if (email != null) return new[] { email, "MicrosoftAccount" };
            var parts = WindowsIdentity.GetCurrent().Name.Split('\\');
            return parts.Length == 2 ? new[] { parts[1], parts[0] } : new[] { parts[0], Environment.MachineName };
        }

        // Null when done; otherwise what to tell the user. Nothing changes unless Windows accepts the password.
        internal static string Apply(string password)
        {
            var account = Account();
            IntPtr token;
            if (!LogonUser(account[0], account[1], password, 2, 0, out token))
            {
                int code = Marshal.GetLastWin32Error();
                if (code == 1326) return L.T("Windows не принимает этот пароль. Проверьте раскладку и Caps Lock.", "Windows does not accept this password. Check the keyboard layout and Caps Lock.");
                if (code == 1327) return L.T("Windows не разрешает вход с этим паролем (например, он пустой).", "Windows does not allow signing in with this password (it may be empty).");
                return L.T("Windows не дала войти с этим паролем (код ", "Windows did not allow signing in with this password (code ") + code + L.T(
                    "). Если в учётной записи Microsoft включён вход без пароля, сначала верните пароль на account.microsoft.com.",
                    "). If your Microsoft account is set to sign in without a password, add a password on account.microsoft.com first.");
            }
            CloseHandle(token);

            int stored = Store(password);
            if (stored != 0) return L.T("Не удалось сохранить пароль (код ", "Could not store the password (code ") + stored + ").";
            using (var key = Registry.LocalMachine.CreateSubKey(Winlogon))
            {
                key.SetValue("AutoAdminLogon", "1");
                key.SetValue("DefaultUserName", account[0]);
                key.SetValue("DefaultDomainName", account[1]);
                key.SetValue("AutoLogonSID", WindowsIdentity.GetCurrent().User.Value);
                key.DeleteValue("DefaultPassword", false);
                key.DeleteValue("AutoLogonCount", false);
            }
            // Windows 11 turns automatic sign-in off while "Windows Hello only" sign-in is on.
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device", true))
                if (key != null) key.SetValue("DevicePasswordLessBuildVersion", 0, RegistryValueKind.DWord);
            return null;
        }

        static UnicodeString Text(string value)
        {
            var text = new UnicodeString();
            text.Buffer = Marshal.StringToHGlobalUni(value);
            text.Length = (ushort)(value.Length * 2);
            text.MaximumLength = (ushort)(text.Length + 2);
            return text;
        }

        static int Store(string password)
        {
            var attributes = new ObjectAttributes();
            attributes.Length = Marshal.SizeOf(attributes);
            IntPtr policy;
            uint status = LsaOpenPolicy(IntPtr.Zero, ref attributes, 0x000F0FFF, out policy);
            if (status != 0) return LsaNtStatusToWinError(status);
            var key = Text("DefaultPassword");
            var data = Text(password);
            try { return LsaNtStatusToWinError(LsaStorePrivateData(policy, ref key, ref data)); }
            finally
            {
                for (int i = 0; i < data.Length; i++) Marshal.WriteByte(data.Buffer, i, 0);
                Marshal.FreeHGlobal(key.Buffer);
                Marshal.FreeHGlobal(data.Buffer);
                LsaClose(policy);
            }
        }
    }
}
