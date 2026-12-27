using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using CrazyBirdMod.Core;
using Microsoft.Win32;

namespace CrazyBirdMod.UI;

/// <summary>Turns a mod into one file for other people.</summary>
public sealed class CompilerPage : ContentControl
{
    readonly ContentControl top = new() { Focusable = false }, result = new() { Focusable = false };
    readonly TextBlock status = Ui.Text("", 13, soft: true);
    readonly Button go;
    string folder; bool tryIt = true, busy;

    public CompilerPage()
    {
        Focusable = false; AllowDrop = true;
        go = Ui.Button("Compile", Run, "Primary", "\uE7B8"); go.Height = 42; go.MinWidth = 150; go.HorizontalAlignment = HorizontalAlignment.Left; status.VerticalAlignment = VerticalAlignment.Center;
        var head = Ui.V(4, Ui.Title("Mod compiler"), Ui.Text("Turns a mod into one file. Other people drop that file into their CrazyBirdMod window, and the mod is in their game.", soft: true));
        var page = Ui.V(0, head, top, Ui.H(14, go, status).Pad(0, 18), result.Pad(0, 24)); page.MaxWidth = 760; page.HorizontalAlignment = HorizontalAlignment.Left;
        Content = Ui.Scroll(page.Pad(32, 26, 32, 24)); State.ModsChanged += Fill; Fill();
        // A mod folder dropped here gets compiled where it is, instead of being added to the list.
        PreviewDrop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } f && File.Exists(Path.Combine(f[0], "mod.json"))) { e.Handled = true; Select(f[0]); } };
    }

    /// <summary>Shows one mod here, ready to compile.</summary>
    public void Select(string dir) { folder = dir; result.Content = null; status.Text = ""; Fill(); }

    void Fill()
    {
        if (folder == null || !Directory.Exists(folder)) folder = State.Mods.FirstOrDefault()?.Dir;
        var list = State.Mods.Select(m => (m.Dir, m.Name)).ToList(); if (folder != null && list.All(x => x.Dir != folder)) list.Add((folder, Mod.Read(folder).Name + " (" + folder + ")"));
        FrameworkElement pick = list.Count == 0 ? Ui.Text("No mods yet. Make one on the Create page, or choose a mod folder.", soft: true) : Ui.Choice(list.Select(x => (x.Dir, x.Name)), folder, d => { if (d != folder) Select(d); }, 300).Name("Mod");
        top.Content = Ui.V(0, Ui.Row("Mod", folder == null ? null : Mod.Read(folder).Contents, Ui.H(8, pick, Ui.Button("Choose folder", Choose))).Pad(0, 22), Games(),
            Ui.Row("Try it in the game first", "Starts the game out of sight, plays a small level and reports what the mod's scripts do wrong.", Ui.Switch(tryIt, v => tryIt = v).Name("Try it in the game first")));
        go.IsEnabled = folder != null && !busy;
    }
    /// <summary>Which games the file will say it is for.</summary>
    FrameworkElement Games()
    {
        if (folder == null) return null; var m = State.Mods.FirstOrDefault(x => x.Dir == folder) ?? Mod.Read(folder);
        return CreatePage.GamesRow(m, m.SaveInfo);
    }
    void Choose()
    {
        var d = new OpenFolderDialog { Title = "Choose a mod folder. It has a mod.json in it." }; if (d.ShowDialog(Window.GetWindow(this)) != true) return;
        if (!File.Exists(Path.Combine(d.FolderName, "mod.json"))) throw new ModException("There is no mod.json in that folder, so it isn't a mod."); Select(d.FolderName);
    }

    async void Run()
    {
        if (busy || folder == null) return; busy = true; go.IsEnabled = false; result.Content = null; Doc.FlushAll();
        var mod = Mod.Read(folder); var file = Path.Combine(Compiler.OutputDir, Compiler.FileName(mod)); var others = State.Mods.ToList(); var profile = State.Profile; bool test = tryIt; var progress = new Progress<string>(s => { if (busy) status.Text = s; });
        try { var r = await Task.Run(() => Compiler.Compile(mod, file, profile, others, test, progress: progress)); busy = false; Show(mod, r); }
        catch (Exception e) when (e is ModException or IOException or UnauthorizedAccessException) { busy = false; status.Text = ""; Dialogs.Message("The mod couldn't be compiled", e.Message); }
        busy = false; go.IsEnabled = true;
    }
    void Show(Mod mod, CompileResult r)
    {
        int bad = r.Mistakes.Count(); var list = Ui.V(10); status.Text = r.File != null ? $"Done in {r.Seconds:0.0} seconds" : "Not compiled";
        if (r.File != null)
            list.Children.Add(new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(18, 16, 18, 16), Child = Ui.Cols("auto * auto", Ui.Icon("\uE73E", 24).Use(TextBlock.ForegroundProperty, "Good").Pad(0, 0, 16),
                Ui.V(2, Ui.Text(Path.GetFileName(r.File), 15, bold: true), Ui.Text($"{Bytes(r.Size)}, {r.Files} files. Give this file to other people.", 12.5, soft: true)), Ui.Button("Show in folder", () => Process.Start("explorer.exe", $"/select,\"{r.File}\""), null, "\uE838").Pad(12)) }.Use(Border.BorderBrushProperty, "Line"));
        else list.Children.Add(Ui.Text(bad == 1 ? "One mistake has to be fixed first" : $"{bad} mistakes have to be fixed first", 15, bold: true));
        foreach (var f in r.Findings.OrderBy(f => !f.Mistake))
        {
            var where = f.Where.Length == 0 ? null : f.Where + (f.Line > 0 ? $", line {f.Line}" : ""); var text = Ui.V(1, where == null ? null : Ui.Text(where, 12.5, soft: true), Ui.Text(f.Text));
            var full = f.Where.Length == 0 ? null : Path.Combine(mod.Dir, f.Where.Replace('/', '\\'));
            list.Children.Add(Ui.Cols("auto * auto", Ui.Icon(f.Mistake ? "\uE783" : "\uE946", 17).Use(TextBlock.ForegroundProperty, f.Mistake ? "Bad" : "Soft").Pad(2, 0, 14), text, full == null || !File.Exists(full) ? null : Ui.Button("Open", () => Process.Start(new ProcessStartInfo(full) { UseShellExecute = true }), "Ghost").Pad(12)));
        }
        result.Content = list;
    }
    public static string Bytes(long n) => n < 1024 * 1024 ? $"{Math.Max(1, n / 1024)} KB" : $"{n / 1048576.0:0.0} MB";
}
