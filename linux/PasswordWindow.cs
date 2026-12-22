using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Rubrica
{
    /// <summary>Asks for the certificate password and closes with the certificates once it is right.</summary>
    sealed class PasswordWindow : Window
    {
        public PasswordWindow(string file)
        {
            Title = L.T("Contraseña del certificado", "Certificate password");
            Width = 380; SizeToContent = SizeToContent.Height; CanResize = false; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var label = new TextBlock { Text = L.T("Contraseña de ", "Password for ") + Path.GetFileName(file), TextWrapping = TextWrapping.Wrap };
            var box = new TextBox { PasswordChar = '•', Margin = new Thickness(0, 8, 0, 0) };
            AutomationProperties.SetName(box, Title);
            var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), IsVisible = false };
            error.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Bad"));
            AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
            var cancel = new Button { Content = L.T("Cancelar", "Cancel"), IsCancel = true };
            var ok = new Button { Content = L.T("Abrir", "Open"), IsDefault = true, Classes = { "primary" }, Height = 34 };
            cancel.Click += (s, e) => Close(null);
            ok.Click += async (s, e) =>
            {
                ok.IsEnabled = box.IsEnabled = false;
                var password = box.Text ?? "";
                List<CertItem> found = null;
                try { found = await Task.Run(() => FileCerts.Load(file, password)); }
                catch (Exception x)
                {
                    error.Text = x is SignException ? x.Message : L.T("No se puede leer el archivo: ", "Cannot read the file: ") + x.Message.Trim();
                    error.IsVisible = true;
                }
                if (found != null) { Close(found); return; }
                ok.IsEnabled = box.IsEnabled = true;
                box.SelectAll(); box.Focus();
            };
            Content = new StackPanel
            {
                Margin = new Thickness(22),
                Children =
                {
                    label, box, error,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 18, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } }
                }
            };
            Opened += (s, e) => box.Focus();
        }
    }
}
