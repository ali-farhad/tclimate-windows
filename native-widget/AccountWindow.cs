using System.Drawing;
using System.Windows.Forms;

internal sealed class AccountWindow : Form
{
    private readonly TextBox email = new() { PlaceholderText = "TCL Home email", Dock = DockStyle.Fill };
    private readonly TextBox password = new() { PlaceholderText = "TCL Home password", UseSystemPasswordChar = true, Dock = DockStyle.Fill };
    private readonly ComboBox region = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly Button signIn = new() { Text = "Sign in", AutoSize = true };
    private readonly Button signOut = new() { Text = "Sign out", AutoSize = true, Enabled = false };
    private readonly Label status = new() { Text = "Sign in with the account you use in TCL Home.", AutoSize = true, MaximumSize = new(360, 0) };

    internal AccountWindow()
    {
        Text = "TCLimate AC";
        ClientSize = new(420, 320);
        MinimumSize = new(420, 350);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.FromArgb(241, 247, 244);
        var form = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(24), ColumnCount = 1 };
        form.Controls.Add(new Label { Text = "TCL Home account", AutoSize = true, Font = new(Font.FontFamily, 19, FontStyle.Bold) });
        form.Controls.Add(new Label { Text = "Account region", AutoSize = true });
        form.Controls.Add(region);
        form.Controls.Add(new Label { Text = "Email", AutoSize = true });
        form.Controls.Add(email);
        form.Controls.Add(new Label { Text = "Password", AutoSize = true });
        form.Controls.Add(password);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.Add(signIn);
        buttons.Controls.Add(signOut);
        form.Controls.Add(buttons);
        form.Controls.Add(status);
        Controls.Add(form);

        region.Items.AddRange(Cloud.Regions.Keys.Cast<object>().ToArray());
        region.SelectedIndex = 0;
        AcceptButton = signIn;

        Shown += async (_, _) =>
        {
            try
            {
                var saved = await Account.Read();
                if (saved is null) return;
                email.Text = saved.Value.Login.Email;
                region.SelectedItem = saved.Value.Login.Region;
                signOut.Enabled = true;
                status.Text = "Signed in. Open the Widgets board to control your AC.";
            }
            catch
            {
                signOut.Enabled = true;
                status.Text = "The saved account could not be read. Sign in again or clear it.";
            }
        };
        signIn.Click += async (_, _) => await Connect();
        signOut.Click += (_, _) =>
        {
            try
            {
                Account.SignOut();
                password.Clear();
                signOut.Enabled = false;
                status.Text = "Signed out.";
            }
            catch { status.Text = "Windows could not clear the saved account. Try again."; }
        };
    }

    private async Task Connect()
    {
        if (email.Text.Trim().Length == 0 || password.Text.Length == 0 || region.SelectedItem is not string selected)
        {
            status.Text = "Enter your TCL Home email, password and account region.";
            return;
        }
        var hadAccount = signOut.Enabled;
        signIn.Enabled = signOut.Enabled = false;
        status.Text = "Connecting to TCL Home…";
        var login = new Login(email.Text.Trim(), Cloud.PasswordHash(password.Text), selected);
        password.Clear();
        try
        {
            await new Cloud(login).SignIn();
            await Account.Save(login);
            signOut.Enabled = true;
            status.Text = "Connected. Open the Widgets board and press Refresh.";
        }
        catch (TclError error) { signOut.Enabled = hadAccount; status.Text = error.Message; }
        catch { signOut.Enabled = hadAccount; status.Text = "Windows could not save the account. Try again."; }
        finally { signIn.Enabled = true; }
    }
}
