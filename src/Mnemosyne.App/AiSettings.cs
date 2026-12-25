using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Mnemosyne.Core.Services;

namespace Mnemosyne.App;

/// <summary>Everything about the AI: Claude, local models, the Claude desktop app and Stable Diffusion.</summary>
public sealed class AiSettings : Dialog
{
    readonly SettingsStore store;
    readonly PasswordBox key;
    readonly TextBlock keyStatus = Help(""), localStatus = Help(""), connectorStatus = Help(""), imageStatus = Help("");
    readonly ComboBox model, effort, localModel;
    readonly CheckBox sendImage, connector;
    readonly TextBox localUrl, imageUrl;
    readonly Button removeKey = new() { Content = "Remove key" };
    bool saved;

    AiSettings(Window owner, SettingsStore store, LocalClient local, StableDiffusion pictures, Func<bool, string?> setConnector, Func<bool> connectorOn) : base(owner, "AI Settings", 580)
    {
        this.store = store;
        var s = store.Current;

        // Claude
        key = new PasswordBox().Named("set-key", "API key");
        ShowKeyStatus();
        var models = ClaudeClient.Models.Select(m => (m.Id, m.Label)).ToList();
        if (models.All(m => m.Id != s.ClaudeModel)) models.Add((s.ClaudeModel, s.ClaudeModel)); // an older choice stays available
        model = Form.Choice(models, s.ClaudeModel, _ => { }).Named("set-claude-model", "Model");
        effort = Form.Choice([("low", "Low (quick)"), ("medium", "Medium"), ("high", "High (most careful)")], s.ClaudeEffort, _ => { }).Named("set-claude-effort", "Effort");
        sendImage = new CheckBox { Content = "Let Claude see the image (recommended)", IsChecked = s.SendCanvasImage }.Named("set-send-image");
        var claude = Section("Claude",
            Linked("Claude needs an API key from ", ("platform.claude.com", "https://platform.claude.com/settings/keys"), ". You pay Anthropic per request, usually a few cents. The key is stored encrypted on this computer."),
            Row(Labeled("API key (starts with sk-ant-)", key), removeKey.Named("set-key-remove").On(RemoveKey)),
            keyStatus,
            Ui.Table("* 12 170", "Auto", Labeled("Model", model).At(), Labeled("Effort", effort).At(0, 2)),
            sendImage);

        // Local AI
        localUrl = new TextBox { Text = s.LocalBaseUrl }.Named("set-local-url", "Server address");
        var preset = Form.Choice([("", "Choose..."), ("http://localhost:11434/v1", "Ollama"), ("http://localhost:1234/v1", "LM Studio")], "", v =>
        {
            if (v.Length > 0) localUrl.Text = v;
        }).Named("set-local-preset", "Preset");
        localModel = new ComboBox { IsEditable = true, Text = s.LocalModel, Tag = "e.g. qwen2.5:7b" }.Named("set-local-model", "Model name");
        var find = new Button { Content = "Find models" }.Named("set-find-models");
        find.On(async () =>
        {
            find.IsEnabled = false;
            localStatus.Text = "Looking...";
            try
            {
                var found = await local.Models(localUrl.Text.Trim());
                string typed = localModel.Text;
                localModel.ItemsSource = found;
                localModel.Text = typed.Length == 0 && found.Count > 0 ? found[0] : typed;
                localStatus.Text = found.Count > 0 ? $"Found: {string.Join(", ", found)}" : "The server is running but has no models. Download one in Ollama or LM Studio first.";
            }
            catch (AiException e)
            {
                localStatus.Text = e.Message;
            }
            find.IsEnabled = true;
        });
        var localPart = Section("Local AI",
            Linked("Runs free models on your own computer with ", ("Ollama", "https://ollama.com"), " or ", ("LM Studio", "https://lmstudio.ai"), ". Pick a model that supports \"tools\", such as Qwen or Llama 3.1+."),
            Ui.Table("* 12 170", "Auto", Labeled("Server address", localUrl).At(), Labeled("Preset", preset).At(0, 2)),
            Row(Labeled("Model", localModel), find), localStatus);

        // The Claude desktop app. The switch works straight away.
        connector = new CheckBox { Content = "Let the Claude app use Mnemosyne", IsChecked = connectorOn() }.Named("set-connector");
        void ShowConnector(string? problem = null) => connectorStatus.Text = problem ?? (connectorOn()
            ? "On. The Claude app can use Mnemosyne while it is open."
            : "Off. Turn it on, then click \"Add to Claude app\" once.");
        connector.Click += (_, _) => ShowConnector(setConnector(connector.IsChecked == true));
        ShowConnector();
        string program = Environment.ProcessPath!;
        var add = new Button { Content = "Add to Claude app" }.Named("set-connector-add").On(() =>
        {
            if (Mnemosyne.App.Ask.Show(this, "Add to Claude app", "Add Mnemosyne to the Claude app's settings?",
                    $"This adds one entry named \"mnemosyne\" to {ClaudeApp.ConfigFile}. Your other settings stay as they are, and a copy of the file is kept next to it.", "Cancel", "Add") != 1) return;
            if (connector.IsChecked != true)
            {
                connector.IsChecked = true;
                if (setConnector(true) is { } problem)
                {
                    ShowConnector(problem);
                    return;
                }
            }
            try
            {
                ClaudeApp.Add(ClaudeApp.ConfigFile, program);
                connectorStatus.Text = "Added. Restart the Claude app, then ask it something like \"draw a lighthouse in Mnemosyne\".";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException or AiException)
            {
                connectorStatus.Text = $"Could not change the Claude app's settings: {e.Message} You can use Copy setup instead.";
            }
        });
        var copy = new Button { Content = "Copy setup" }.Named("set-connector-copy").On(() =>
        {
            connectorStatus.Text = PictureClipboard.TrySetText(ClaudeApp.Snippet(program))
                ? "Setup copied. Paste it into the Claude app: Settings > Developer > Edit Config, then restart the Claude app."
                : "Windows did not let Mnemosyne use the clipboard. Please try again.";
        });
        var desktop = Section("Claude desktop app",
            Help("Let the Claude app on this computer edit your images in Mnemosyne: ask Claude in its own chat window and watch it work here. Uses your Claude app account, no API key needed."),
            connector, Ui.Line(add, copy.Margin(8)), connectorStatus);

        // Stable Diffusion
        imageUrl = new TextBox { Text = s.ImageGenUrl, Tag = "http://127.0.0.1:7860" }.Named("set-imagegen-url", "Image server address");
        var test = new Button { Content = "Test" }.Named("set-imagegen-test");
        test.On(async () =>
        {
            test.IsEnabled = false;
            imageStatus.Text = "Checking...";
            try
            {
                var found = await pictures.Test(imageUrl.Text.Trim());
                imageStatus.Text = $"Connected. Models: {(found.Count > 0 ? string.Join(", ", found.Take(5)) : "none found")}";
            }
            catch (AiException e)
            {
                imageStatus.Text = e.Message;
            }
            test.IsEnabled = true;
        });
        var images = Section("Image generation",
            Linked("Create pictures from a description with Stable Diffusion running on your own computer (free). Works with ", ("Forge", "https://github.com/lllyasviel/stable-diffusion-webui-forge"), ", AUTOMATIC1111 or SD.Next started with the --api option."),
            Row(Labeled("Server address", imageUrl), test), imageStatus);

        Body.Child = new ScrollViewer { Content = Ui.Column(claude, localPart, desktop, images), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 10, 0) };
        AddButton("Cancel", Close);
        AddButton("Save", Save, main: true);
        Loaded += (_, _) => key.Focus();
    }

    /// <summary>True when something was saved.</summary>
    public static bool Show(Window owner, SettingsStore store, LocalClient local, StableDiffusion pictures, Func<bool, string?> setConnector, Func<bool> connectorOn)
    {
        var d = new AiSettings(owner, store, local, pictures, setConnector, connectorOn);
        d.ShowDialog();
        return d.saved;
    }

    void ShowKeyStatus()
    {
        removeKey.IsEnabled = store.HasApiKey;
        keyStatus.Text = store.HasApiKey ? "A key is saved (encrypted). Type a new one to replace it." : "No key saved yet.";
    }

    void RemoveKey()
    {
        store.SetApiKey(null);
        key.Clear();
        saved = true;
        ShowKeyStatus();
    }

    void Save()
    {
        string typed = key.Password.Trim();
        bool ok = typed.Length == 0 || store.SetApiKey(typed);
        ok &= store.Update(s => s with
        {
            ClaudeModel = (string)model.SelectedValue, ClaudeEffort = (string)effort.SelectedValue, SendCanvasImage = sendImage.IsChecked == true,
            LocalBaseUrl = Or(localUrl.Text, "http://localhost:11434/v1"), LocalModel = localModel.Text.Trim(), ImageGenUrl = Or(imageUrl.Text, "http://127.0.0.1:7860"),
        });
        saved = true;
        if (!ok) Mnemosyne.App.Ask.Show(this, "AI Settings", "The settings could not be saved.", store.Problem, "OK");
        Close();

        static string Or(string text, string fallback) => text.Trim() is { Length: > 0 } t ? t : fallback;
    }

    static TextBlock Help(string text) => Ui.Words(text, "Help");

    static FrameworkElement Section(string title, params FrameworkElement[] parts)
    {
        var p = Ui.Column(Ui.Words(title, size: 14, bold: true).Margin(0, 0, 0, 6));
        foreach (var e in parts) p.Children.Add(e.Margin(0, p.Children.Count > 1 ? 9 : 0));
        return new Border { Background = Ui.Brush("Bar"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 13), Child = p, Margin = new Thickness(0, 0, 0, 10) };
    }

    static FrameworkElement Labeled(string label, FrameworkElement box) => Ui.Column(Ui.Words(label).Margin(0, 0, 0, 4), box);

    static FrameworkElement Row(FrameworkElement wide, Button button)
    {
        button.VerticalAlignment = VerticalAlignment.Bottom;
        return Ui.Table("* Auto", "Auto", wide.At(), button.Margin(8).At(0, 1));
    }

    static TextBlock Linked(params object[] parts)
    {
        var t = Help("");
        foreach (var p in parts)
        {
            if (p is ValueTuple<string, string> link)
            {
                var h = new Hyperlink(new Run(link.Item1)) { NavigateUri = new Uri(link.Item2), ToolTip = link.Item2 };
                h.RequestNavigate += (_, e) => OpenLink(e.Uri.AbsoluteUri);
                t.Inlines.Add(h);
            }
            else t.Inlines.Add((string)p);
        }
        return t;
    }

    /// <summary>Opens a web page in the normal browser.</summary>
    public static void OpenLink(string address)
    {
        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
