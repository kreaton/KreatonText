using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KreatonText.Views;

/// <summary>Version, credits and "Check for updates". The credits mirror THIRD-PARTY-NOTICES.md.</summary>
public static class AboutDialog
{
    public static void Show(Window owner) => Make(owner).ShowDialog();

    public static Window Make(Window owner)
    {
        var logo = Picture("KreatonText.png", 64, 64);
        logo.VerticalAlignment = VerticalAlignment.Top;
        var name = Ui.Text("Kreaton Text"); name.FontSize = 22; name.FontWeight = FontWeights.SemiBold;
        var head = Ui.Row(18, logo, new Stack { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { name, Ui.Text(BuildInfo.Display, "dim") } });

        var check = new Button { Content = "Check for updates" }.Cls("dlg");
        var status = Paragraph(null, "dim"); status.VerticalAlignment = VerticalAlignment.Center; status.MaxWidth = 280;
        var auto = Paragraph("New versions are also downloaded automatically when the app starts and installed when you close it.", "dim"); auto.FontSize = 11;

        var coffee = Link(BuildInfo.BuyMeACoffeeUrl, new InlineUIContainer(Picture("bmc-button.png", 128, 36)));
        coffee.TextDecorations = null;
        System.Windows.Automation.AutomationProperties.SetName(coffee, "Buy me a coffee");

        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right }.Cls("dlg", "primary");
        var w = Dialogs.Make(owner, "About Kreaton Text", new Stack
        {
            Margin = new(20), Spacing = 14, Children =
            {
                head,
                new Stack { Spacing = 6, Children = { Ui.Row(12, check, status), auto } },
                Paragraph("A text editor for code, JSON, XML and CSV files: highlighting for about 45 languages, a structure view for JSON and XML, a table for CSV, and block editing."),
                new Stack { Spacing = 2, Children =
                {
                    Line(Link("https://github.com/kreaton", new Run(BuildInfo.Copyright)), Dot(), Link(BuildInfo.RepoUrl + "/blob/main/LICENSE", new Run("MIT License"))),
                    Line(Link(BuildInfo.RepoUrl, new Run("github.com/kreaton/KreatonText"))),
                    Paragraph("Idea and ownership: Per Hejndorf. Code written with Claude (Anthropic) in Claude Code.", "dim"),
                } },
                Line(coffee),
                new Stack { Spacing = 4, Children =
                {
                    Ui.Text("Built with", "title"),
                    Line(Link("https://dotnet.microsoft.com", new Run(".NET 10 and WPF")), Dot(), Link("https://github.com/icsharpcode/AvalonEdit", new Run("AvalonEdit")), Dot(),
                        Link("https://github.com/danipen/TextMateSharp", new Run("TextMateSharp")), Dot(), Link("https://www.jetbrains.com/lp/mono/", new Run("JetBrains Mono")), Dot(),
                        Link("https://velopack.io", new Run("Velopack"))),
                    Paragraph("Not affiliated with JetBrains or Notepad++.", "dim"),
                } },
                ok,
            }
        }, 480);
        ok.Click += (_, _) => w.Close();
        check.Click += async (_, _) => await CheckForUpdates(w, check, status);
        return w;
    }

    /// <summary>Checks GitHub releases through Velopack and offers to install a newer version.</summary>
    static async Task CheckForUpdates(Window about, Button button, TextBlock status)
    {
        if (!Updater.IsAvailable) { status.Text = "Updates only work in the installed app."; return; }
        var main = about.Owner; // this window can be closed while it waits for GitHub
        button.IsEnabled = false;
        status.Text = "Checking…";
        try
        {
            if (await Updater.DownloadLatestAsync() is not { } update) { status.Text = "You have the latest version."; return; }
            if (Updater.IsAnotherCopyRunning()) { status.Text = $"Version {update.Version} is ready. It installs when you close all open copies of the app."; return; }
            status.Text = $"Version {update.Version} is ready. It installs when you close the app.";
            if (!about.IsVisible) return;
            if (await Dialogs.Ask(about, "Update available", $"Version {update.Version} is ready. Do you want to restart the app and install it now?\n\nIf you choose Later, it installs when you close the app.", "Restart now", "Later") != 0) return;
            about.Close();
            Updater.CloseAndInstall(main);
        }
        catch (Exception e) { status.Text = "Update failed: " + e.Message; }
        finally { button.IsEnabled = true; }
    }

    static Image Picture(string asset, double width, double height)
    {
        var i = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/KreatonText;component/Assets/" + asset)), Width = width, Height = height };
        RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
        return i;
    }

    static TextBlock Paragraph(string? text, string? cls = null) { var t = Ui.Text(text, cls); t.TextWrapping = TextWrapping.Wrap; return t; }
    static TextBlock Line(params Inline[] parts) { var t = new TextBlock { TextWrapping = TextWrapping.Wrap }; t.Inlines.AddRange(parts); return t; }
    static Run Dot() => new(" · ");

    static Hyperlink Link(string url, Inline content)
    {
        var h = new Hyperlink(content) { ToolTip = url.Replace("https://", "") };
        h.SetResourceReference(TextElement.ForegroundProperty, "Accent");
        h.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { } };
        return h;
    }
}
