using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PocketAI
{
    public class ChatForm : Form
    {
        private readonly string appDir;
        private WebView2 web;
        private string url;
        private bool ready = false;

        public ChatForm(string appDir, string url, Icon icon)
        {
            this.appDir = appDir;
            this.url = url;
            Text = "OffLineAI";
            ClientSize = new Size(1180, 780);
            MinimumSize = new Size(720, 480);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            if (icon != null) this.Icon = icon;
            DoubleBuffered = true;

            web = new WebView2();
            web.Dock = DockStyle.Fill;
            web.DefaultBackgroundColor = Color.White;
            Controls.Add(web);

            Load += new EventHandler(OnLoad);
            FormClosing += new FormClosingEventHandler(OnClosing);
        }

        private async void OnLoad(object sender, EventArgs e)
        {
            try
            {
                string dataDir = Path.Combine(Path.GetTempPath(), "offlineai-webview2");
                CoreWebView2EnvironmentOptions opts = new CoreWebView2EnvironmentOptions();
                opts.AdditionalBrowserArguments = "--disable-features=msWebOOUI,msPdfOOUI,msSmartScreenProtection";
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, dataDir, opts);
                await web.EnsureCoreWebView2Async(env);
                web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                web.CoreWebView2.Settings.AreDevToolsEnabled = false;
                web.CoreWebView2.Settings.IsStatusBarEnabled = false;
                web.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = true;
                web.CoreWebView2.PermissionRequested += delegate(object s, CoreWebView2PermissionRequestedEventArgs ev)
                {
                    if (ev.PermissionKind == CoreWebView2PermissionKind.ClipboardRead)
                    {
                        ev.State = CoreWebView2PermissionState.Allow;
                        ev.Handled = true;
                    }
                };
                web.CoreWebView2.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs ev)
                {
                    ev.Handled = true;
                    try { System.Diagnostics.Process.Start(ev.Uri); } catch (Exception) { }
                };
                ready = true;
                web.CoreWebView2.Navigate(url);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法创建程序内聊天窗口：" + ex.Message + "\n将改用浏览器打开。", "OffLineAI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                try { System.Diagnostics.Process.Start(url); } catch (Exception) { }
                Close();
            }
        }

        public void Navigate(string newUrl)
        {
            url = newUrl;
            if (ready && web.CoreWebView2 != null) web.CoreWebView2.Navigate(newUrl);
        }

        private void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
        }
    }
}
