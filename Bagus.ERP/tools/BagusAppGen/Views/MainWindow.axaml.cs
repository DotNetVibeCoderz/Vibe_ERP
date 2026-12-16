using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using AvaloniaEdit.TextMate;
using BagusAppGen.Ai;
using BagusErp.DevKit;
using CommunityToolkit.Mvvm.Input;
using TextMateSharp.Grammars;

namespace BagusAppGen.Views;

public sealed partial class MainWindow : Window, IDialogs
{
    private static readonly Texts T = App.Texts;
    private readonly MainViewModel _vm;
    private readonly RegistryOptions _grammars = new(ThemeName.LightPlus);
    private readonly TextMate.Installation _colours;
    private bool _closing;

    public MainWindow() : this(new MainViewModel(BagusAppGen.Settings.Load())) { } // for the designer

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        vm.Dialogs = this;
        DataContext = vm;
        InitializeComponent();
        _colours = Editor.InstallTextMate(_grammars);
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.Options.HighlightCurrentLine = true;
        Editor.FontSize = vm.Settings.FontSize;
        Editor.TextArea.Caret.PositionChanged += (_, _) => ShowCaret();
        (Work.ColumnDefinitions[4].Width, Centre.RowDefinitions[3].Height) = (new(vm.Settings.ChatWidth), new(vm.Settings.LogHeight));
        FilesTree.SelectionChanged += (_, _) => { if (FilesTree.SelectedItem is FileNode { IsFolder: false } f && File.Exists(f.Path)) vm.Open(f.Path); };
        vm.PropertyChanged += OnChanged;
        ((INotifyCollectionChanged)vm.Logs).CollectionChanged += (_, e) => { if (e.Action == NotifyCollectionChangedAction.Add) Dispatcher.UIThread.Post(() => { if (vm.Logs.Count > 0) LogList.ScrollIntoView(vm.Logs.Count - 1); }, DispatcherPriority.Background); };
        ChatScroll.ScrollChanged += (_, e) => { if (e.ExtentDelta.Y > 0 && ChatScroll.Offset.Y + ChatScroll.Viewport.Height >= ChatScroll.Extent.Height - e.ExtentDelta.Y - 60) ChatScroll.ScrollToEnd(); };
        Ask.AddHandler(KeyDownEvent, OnAskKey, RoutingStrategies.Tunnel);
        ChatPanel.AddHandler(DragDrop.DropEvent, OnDrop);
        ActualThemeVariantChanged += (_, _) => Colours();
        Colours();
        ShowChat();
        ShowFile();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Current): ShowFile(); break;
            case nameof(MainViewModel.LineNumbers): Editor.ShowLineNumbers = _vm.LineNumbers; break;
            case nameof(MainViewModel.ChatVisible): ShowChat(); break;
        }
    }

    private void Colours() => _colours.SetTheme(_grammars.LoadTheme(ActualThemeVariant == ThemeVariant.Dark ? ThemeName.DarkPlus : ThemeName.LightPlus));

    private void ShowFile()
    {
        var f = _vm.Current;
        (Editor.IsVisible, Welcome.IsVisible, Editor.ShowLineNumbers) = (f is not null, f is null, _vm.LineNumbers);
        Editor.Document = f?.Document ?? new TextDocument();
        var extension = f is null ? "" : Path.GetExtension(f.Path) switch { ".csproj" or ".slnx" or ".props" => ".xml", ".razor" => ".cshtml", ".mod" => ".go", var x => x };
        _colours.SetGrammar(_grammars.GetLanguageByExtension(extension) is { } language ? _grammars.GetScopeByLanguageId(language.Id) : null);
        ShowCaret();
    }

    private void ShowCaret() => _vm.Caret = _vm.Current is null ? "" : T["Line {0}, column {1}", Editor.TextArea.Caret.Line, Editor.TextArea.Caret.Column];

    private void ShowChat()
    {
        var c = Work.ColumnDefinitions;
        if (!_vm.ChatVisible && c[4].Width.Value > 0) _vm.Settings.ChatWidth = c[4].Width.Value;
        c[3].Width = new(_vm.ChatVisible ? 1 : 0);
        c[4].Width = new(_vm.ChatVisible ? _vm.Settings.ChatWidth : 0);
        ChatPanel.IsVisible = ChatSplitter.IsVisible = _vm.ChatVisible;
        c[4].MinWidth = _vm.ChatVisible ? 280 : 0;
    }

    // ---- commands
    private async Task Guard(Func<Task> work)
    {
        try { await work(); }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { _vm.Log(e.Message); _vm.Status = e.Message; }
    }

    /// <summary>False when the person wants to keep working on unsaved files.</summary>
    private async Task<bool> MayLeaveAsync()
    {
        if (!_vm.Files.Any(f => f.Dirty)) return true;
        var answer = await ConfirmDialog.AskAsync(this, T["Save your changes?"], string.Join(", ", _vm.Files.Where(f => f.Dirty).Select(f => f.Name)), T["Save"], null, T["Discard"]);
        if (answer == true) _vm.SaveAll();
        return answer is not null;
    }

    [RelayCommand] private Task New() => Guard(async () =>
    {
        if (!await MayLeaveAsync() || await new NewProjectWindow(_vm).ShowDialog<string?>(this) is not { } folder) return;
        await _vm.OpenProjectAsync(folder);
    });

    [RelayCommand] private Task OpenFolder() => Guard(async () =>
    {
        if (!await MayLeaveAsync()) return;
        var r = await StorageProvider.OpenFolderPickerAsync(new() { Title = T["Open project"] });
        if (r.Count > 0 && r[0].TryGetLocalPath() is { } path) await _vm.OpenProjectAsync(path);
    });

    [RelayCommand] private Task OpenFile() => Guard(async () =>
    {
        foreach (var f in await StorageProvider.OpenFilePickerAsync(new() { Title = T["Open file"], AllowMultiple = true })) if (f.TryGetLocalPath() is { } path) _vm.Open(path);
    });

    [RelayCommand] private Task Save() => Guard(() => { if (_vm.Current is { } f) { f.Save(); _vm.Status = T["Saved"]; } return Task.CompletedTask; });
    [RelayCommand] private Task CloseProject() => Guard(async () => { if (await MayLeaveAsync()) _vm.CloseProject(); });
    [RelayCommand] private Task Build() => _vm.CanBuild ? _vm.BuildAsync() : Task.CompletedTask;
    [RelayCommand] private Task Run() => _vm.CanRun ? _vm.RunAsync() : Task.CompletedTask;
    [RelayCommand] private void Stop() => _vm.Stop();
    [RelayCommand] private void ToggleChat() => _vm.ChatVisible = !_vm.ChatVisible;
    [RelayCommand] private void Exit() => Close();
    [RelayCommand] private async Task OpenUrl() { if (_vm.Url is { } u) await Launcher.LaunchUriAsync(new(u)); }
    [RelayCommand] private async Task Help() => await Launcher.LaunchUriAsync(new("https://github.com/DotNetVibeCoderz/Vibe_ERP/tree/main/Bagus.ERP/docs"));
    [RelayCommand] private Task About() => ConfirmDialog.AskAsync(this, "Bagus App Generator " + DevHost.Version, "Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil", T["Close"], null, null, false);

    [RelayCommand] private async Task Settings()
    {
        if (await new SettingsWindow(_vm.Settings).ShowDialog<bool>(this)) { _vm.RefreshModels(); App.UseTheme(_vm.Settings.Theme); Editor.FontSize = _vm.Settings.FontSize; }
    }

    [RelayCommand] private async Task GoToLine()
    {
        if (_vm.Current is null || await new GoToLineWindow(Editor.Document.LineCount, Editor.TextArea.Caret.Line).ShowDialog<int?>(this) is not { } line) return;
        Editor.TextArea.Caret.Position = new(line, 1);
        Editor.ScrollTo(line, 1);
        Editor.TextArea.Focus();
    }

    // ---- events of items
    private async void OnCloseTab(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not OpenFile f) return;
        if (f.Dirty)
        {
            var answer = await ConfirmDialog.AskAsync(this, T["Save your changes?"], f.Name, T["Save"], null, T["Discard"]);
            if (answer is null) return;
            if (answer == true) f.Save();
        }
        _vm.Close(f);
    }

    private void OnStep(object? sender, RoutedEventArgs e) { if ((sender as Control)?.DataContext is StepPart s) s.Open = !s.Open; }
    private void OnUndo(object? sender, RoutedEventArgs e) { if ((sender as Control)?.DataContext is ChatMessageItem m) _vm.Undo(m); }
    private void OnDetach(object? sender, RoutedEventArgs e) { if ((sender as Control)?.DataContext is Picture p) _vm.Attached.Remove(p); }
    private void OnExample(object? sender, RoutedEventArgs e) { if (sender is Button { Content: TextBlock t }) { _vm.Question = t.Text ?? ""; Ask.Focus(); } }

    private async void OnAttach(object? sender, RoutedEventArgs e)
    {
        foreach (var f in await StorageProvider.OpenFilePickerAsync(new() { Title = T["Attach picture"], AllowMultiple = true, FileTypeFilter = [FilePickerFileTypes.ImageAll] })) if (f.TryGetLocalPath() is { } path) _vm.Attach(path);
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        foreach (var f in e.DataTransfer.TryGetFiles() ?? []) if (f.TryGetLocalPath() is { } path && File.Exists(path)) _vm.Attach(path);
    }

    private void OnAskKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        e.Handled = true;
        _ = _vm.SendAsync();
    }

    public async Task<bool> ConfirmAsync(string title, string text, string action, string? detail = null) => await ConfirmDialog.AskAsync(this, title, text, action, detail) == true;

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closing) return;
        e.Cancel = true;
        if (!await MayLeaveAsync()) return;
        _vm.Stop();
        _vm.StopJack();
        if (_vm.ChatVisible) _vm.Settings.ChatWidth = Work.ColumnDefinitions[4].Width.Value;
        _vm.Settings.LogHeight = Centre.RowDefinitions[3].Height.Value;
        _vm.Settings.Save();
        _closing = true;
        Close();
    }
}
