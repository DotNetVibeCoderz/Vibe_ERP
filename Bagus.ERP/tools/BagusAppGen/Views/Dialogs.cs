using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BagusErp.DevKit;

namespace BagusAppGen.Views;

/// <summary>Small dialogs made in code: a title, a text and buttons. Escape cancels.</summary>
public abstract class Dialog : Window
{
    protected static readonly Texts T = App.Texts;
    protected StackPanel Body { get; } = new() { Spacing = 12 };
    protected StackPanel Buttons { get; } = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };

    protected Dialog(string title, double width)
    {
        (Title, Width, SizeToContent, CanResize, WindowStartupLocation, ShowInTaskbar) = (title, width, SizeToContent.Height, false, WindowStartupLocation.CenterOwner, false);
        Content = new StackPanel { Margin = new(22), Spacing = 18, Children = { Body, Buttons } };
        Body.Children.Add(new TextBlock { Text = title, Classes = { "h" }, TextWrapping = TextWrapping.Wrap });
    }

    protected Button Add(string text, bool primary, Action click)
    {
        var b = new Button { Content = text, Classes = { primary ? "primary" : "plain" }, IsDefault = primary };
        b.Click += (_, _) => click();
        Buttons.Children.Add(b);
        return b;
    }

    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.Key == Key.Escape) Close(); }
}

/// <summary>Answers true for the action, false for the alternative and null when it is cancelled.</summary>
public sealed class ConfirmDialog : Dialog
{
    private ConfirmDialog(string title, string text, string action, string? detail, string? alternative, bool cancel) : base(title, 480)
    {
        Body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        if (detail is not null) Body.Children.Add(new Border { Padding = new(12, 9), CornerRadius = new(6), [!Border.BackgroundProperty] = this.GetResourceObservable("CodeBack").ToBinding(), Child = new SelectableTextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, FontFamily = (FontFamily)Application.Current!.FindResource("Mono")! } });
        if (cancel) Add(T["Cancel"], false, () => Close(null));
        if (alternative is not null) Add(alternative, false, () => Close((bool?)false));
        Add(action, true, () => Close((bool?)true));
    }

    public static Task<bool?> AskAsync(Window owner, string title, string text, string action, string? detail = null, string? alternative = null, bool cancel = true) => new ConfirmDialog(title, text, action, detail, alternative, cancel).ShowDialog<bool?>(owner);
}

public sealed class GoToLineWindow : Dialog
{
    public GoToLineWindow(int lines, int current) : base(T["Go to line"], 320)
    {
        var n = new NumericUpDown { Minimum = 1, Maximum = lines, Value = current, FormatString = "0", Increment = 1, [Avalonia.Automation.AutomationProperties.NameProperty] = T["Line number"] };
        Body.Children.Add(new TextBlock { Text = T["Line number, 1 to {0}", lines] });
        Body.Children.Add(n);
        Add(T["Cancel"], false, () => Close(null));
        Add(T["Go"], true, () => Close((int?)(n.Value ?? current)));
        Opened += (_, _) => n.Focus();
    }
}

/// <summary>Blank project or one of the templates. Returns the new folder.</summary>
public sealed class NewProjectWindow : Dialog
{
    public NewProjectWindow(MainViewModel vm) : base(T["New project"], 620)
    {
        var name = new TextBox { PlaceholderText = "OrderPortal", [Avalonia.Automation.AutomationProperties.NameProperty] = T["Name"] };
        var folder = new TextBox { Text = vm.ProjectsFolder, [Avalonia.Automation.AutomationProperties.NameProperty] = T["Folder"] };
        var language = new ComboBox { ItemsSource = vm.ProgrammingLanguages, SelectedItem = vm.ProgrammingLanguage, MinWidth = 150, [Avalonia.Automation.AutomationProperties.NameProperty] = T["Programming language"] };
        var blank = new RadioButton { Content = T["Blank"], GroupName = "start" };
        var from = new RadioButton { Content = T["From template"], GroupName = "start", IsChecked = true };
        var list = new ListBox { Height = 260, CornerRadius = new(8), [Avalonia.Automation.AutomationProperties.NameProperty] = T["Templates"] };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false, [!TextBlock.ForegroundProperty] = this.GetResourceObservable("Bad").ToBinding() };
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Template>((t, _) => t is null ? null : new StackPanel { Margin = new(0, 4), Children = { new TextBlock { Text = T[t.Name], FontWeight = FontWeight.Bold }, new TextBlock { Text = T[t.Description], Classes = { "quiet" }, TextWrapping = TextWrapping.Wrap } } });
        void Fill() { var all = Templates.All.Where(t => !t.Item && t.Language == (string?)language.SelectedItem).ToList(); list.ItemsSource = all; list.SelectedIndex = 0; }
        language.SelectionChanged += (_, _) => Fill();
        from.IsCheckedChanged += (_, _) => list.IsEnabled = from.IsChecked == true;
        Fill();

        var browse = new Button { Content = T["Choose…"], Classes = { "plain" } };
        browse.Click += async (_, _) => { var r = await StorageProvider.OpenFolderPickerAsync(new()); if (r.Count > 0) folder.Text = Uri.UnescapeDataString(r[0].Path.LocalPath); };
        var place = new DockPanel { Children = { browse, folder } };
        DockPanel.SetDock(browse, Dock.Right);
        browse.Margin = new(8, 0, 0, 0);
        Body.Children.Add(Labelled(T["Name"], name));
        Body.Children.Add(Labelled(T["Folder"], place));
        Body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18, Children = { from, blank, language } });
        Body.Children.Add(list);
        Body.Children.Add(error);
        Add(T["Cancel"], false, () => Close(null));
        Add(T["Create project"], true, () =>
        {
            try
            {
                var n = name.Text?.Trim() ?? "";
                vm.CreateProject(from.IsChecked == true ? (Template?)list.SelectedItem : null, n, folder.Text ?? "");
                vm.ProgrammingLanguage = (string)language.SelectedItem!;
                Close(Path.Combine(folder.Text!, n));
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException) { (error.Text, error.IsVisible) = (e.Message, true); }
        });
        Opened += (_, _) => name.Focus();
    }

    internal static Control Labelled(string label, Control field) => new StackPanel { Spacing = 5, Children = { new TextBlock { Text = label, FontWeight = FontWeight.Bold }, field } };
}

public sealed class SettingsWindow : Dialog
{
    public SettingsWindow(Settings s) : base(T["Settings"], 640)
    {
        TextBox Box(string value, string hint = "", bool secret = false, bool tall = false) => new() { Text = value, PlaceholderText = hint, PasswordChar = secret ? '•' : default, AcceptsReturn = tall, TextWrapping = tall ? TextWrapping.Wrap : TextWrapping.NoWrap, Height = tall ? 150 : double.NaN };
        Control L(string label, Control field) { Avalonia.Automation.AutomationProperties.SetName(field, label); return NewProjectWindow.Labelled(label, field); }
        Control Page(params Control[] fields) { var p = new StackPanel { Spacing = 12, Margin = new(0, 12, 8, 0) }; p.Children.AddRange(fields); return new ScrollViewer { Height = 400, Content = p }; }
        TextBlock Note(string text) => new() { Text = text, Classes = { "quiet" }, TextWrapping = TextWrapping.Wrap };

        var provider = new ComboBox { ItemsSource = Enum.GetValues<Provider>(), SelectedItem = s.Provider, HorizontalAlignment = HorizontalAlignment.Stretch };
        var boxes = s.Providers.ToDictionary(p => p.Key, p => (Models: Box(p.Value.Models, T["Model names, separated by commas"]), Key: Box(p.Value.ApiKey, p.Key == Provider.Ollama ? T["Not needed"] : "", true), Endpoint: Box(p.Value.Endpoint, p.Key == Provider.AzureOpenAI ? "https://NAME.openai.azure.com" : "")));
        var panels = boxes.ToDictionary(b => b.Key, b => new StackPanel { Spacing = 12, Children = { L(T["Models"], b.Value.Models), L(T["API key"], b.Value.Key), L(T["Endpoint"], b.Value.Endpoint) } });
        var workspace = Box(s.ClaudeWorkspace, T["Only when the key is not tied to one workspace"]);
        panels[Provider.Claude].Children.Add(L(T["Workspace ID"], workspace));
        void Show() { foreach (var (p, panel) in panels) panel.IsVisible = p == (Provider)provider.SelectedItem!; }
        provider.SelectionChanged += (_, _) => Show();
        Show();
        var temperature = new NumericUpDown { Minimum = 0, Maximum = 2, Increment = 0.1m, Value = (decimal)s.Temperature, FormatString = "0.0" };
        var ai = new StackPanel { Spacing = 12 };
        ai.Children.AddRange(panels.Values);

        var prompt = Box(s.SystemPrompt.Length > 0 ? s.SystemPrompt : Ai.Jack.DefaultPrompt, tall: true);
        prompt.Height = 290;
        var reset = new Button { Content = T["Use the original instructions"], Classes = { "plain" } };
        reset.Click += (_, _) => prompt.Text = Ai.Jack.DefaultPrompt;
        var tavily = Box(s.TavilyKey, secret: true);
        var (url, id, secret) = (Box(s.ErpUrl), Box(s.ErpClientId), Box(s.ErpClientSecret, secret: true));
        (string Code, string Name)[] languages = [("", T["Same as the computer"]), ("id", "Bahasa Indonesia"), ("en", "English")];
        (string Code, string Name)[] themes = [("System", T["Same as the computer"]), ("Light", T["Light"]), ("Dark", T["Dark"])];
        var language = new ComboBox { ItemsSource = languages.Select(x => x.Name).ToArray(), SelectedIndex = Math.Max(0, Array.FindIndex(languages, x => x.Code == s.UiLanguage)), HorizontalAlignment = HorizontalAlignment.Stretch };
        var theme = new ComboBox { ItemsSource = themes.Select(x => x.Name).ToArray(), SelectedIndex = Math.Max(0, Array.FindIndex(themes, x => x.Code == s.Theme)), HorizontalAlignment = HorizontalAlignment.Stretch };
        var size = new NumericUpDown { Minimum = 8, Maximum = 40, Increment = 1, Value = (decimal)s.FontSize, FormatString = "0" };

        Body.Children.Add(new TabControl { Padding = new(0), ItemsSource = new[]
        {
            new TabItem { Header = T["Models"], FontSize = 14, Content = Page(L(T["Provider"], provider), ai, L(T["Temperature"], temperature), Note(T["Current Claude models and the reasoning models of OpenAI do not take a temperature; it is left out for them."])) },
            new TabItem { Header = "Jack", FontSize = 14, Content = Page(L(T["Instructions"], prompt), reset) },
            new TabItem { Header = T["Connections"], FontSize = 14, Content = Page(Note(T["Jack reads types, functions and sample records of this ERP, and Deploy sends plugins to it. Create an API client in the ERP under Administration > Users and roles."]), L(T["ERP address"], url), L("Client id", id), L("Client secret", secret), L(T["Tavily API key, for internet search"], tavily)) },
            new TabItem { Header = T["Appearance"], FontSize = 14, Content = Page(L(T["Language"], language), Note(T["The language changes when the program starts again."]), L(T["Theme"], theme), L(T["Font size of the editor"], size)) }
        } });
        Body.Children.Add(Note(T["Saved in {0}", Settings.DefaultFile]));
        Add(T["Cancel"], false, () => Close(false));
        Add(T["Save settings"], true, () =>
        {
            foreach (var (p, b) in boxes) (s.Providers[p].Models, s.Providers[p].ApiKey, s.Providers[p].Endpoint) = (b.Models.Text?.Trim() ?? "", b.Key.Text?.Trim() ?? "", b.Endpoint.Text?.Trim() ?? "");
            var chosen = (Provider)provider.SelectedItem!;
            if (chosen != s.Provider || !s.Providers[chosen].ModelList.Contains(s.Model)) if (s.Providers[chosen].Ready(chosen)) (s.Provider, s.Model) = (chosen, s.Providers[chosen].ModelList[0]);
            s.ClaudeWorkspace = workspace.Text?.Trim() ?? "";
            s.Temperature = (double)(temperature.Value ?? 0.2m);
            s.SystemPrompt = prompt.Text?.Trim() is { Length: > 0 } text && text.ReplaceLineEndings("\n") != Ai.Jack.DefaultPrompt.Trim().ReplaceLineEndings("\n") ? text : "";
            (s.TavilyKey, s.ErpUrl, s.ErpClientId, s.ErpClientSecret) = (tavily.Text?.Trim() ?? "", url.Text?.Trim() ?? "", id.Text?.Trim() ?? "", secret.Text?.Trim() ?? "");
            (s.UiLanguage, s.Theme, s.FontSize) = (languages[Math.Max(0, language.SelectedIndex)].Code, themes[Math.Max(0, theme.SelectedIndex)].Code, (double)(size.Value ?? 14));
            s.Save();
            Close(true);
        });
    }
}
