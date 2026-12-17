using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using AvaloniaEdit;
using AvaloniaEdit.TextMate;
using TextMateSharp.Grammars;

namespace BagusErp.Gallery.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly GalleryModel _model;
    private readonly RegistryOptions _grammars = new(ThemeName.DarkPlus);
    private readonly TextMate.Installation _colours, _answerColours;

    public MainWindow() : this(new GalleryModel()) { }

    public MainWindow(GalleryModel model)
    {
        InitializeComponent();
        DataContext = _model = model;
        var editor = this.FindControl<TextEditor>("Editor")!;
        var answer = this.FindControl<TextEditor>("Answer")!;
        _colours = editor.InstallTextMate(_grammars);
        _answerColours = answer.InstallTextMate(_grammars);
        _answerColours.SetGrammar(_grammars.GetScopeByLanguageId(_grammars.GetLanguageByExtension(".json").Id));
        // The slanted soga strokes under the band, as in the ERP.
        this.FindControl<Border>("Stripes")!.Background = new LinearGradientBrush { SpreadMethod = GradientSpreadMethod.Repeat, StartPoint = new(0, 0, RelativeUnit.Absolute), EndPoint = new(9, 5, RelativeUnit.Absolute),
            GradientStops = { new(Color.Parse("#C9772B"), 0), new(Color.Parse("#C9772B"), .35), new(Color.Parse("#16254A"), .35), new(Color.Parse("#16254A"), 1) } };
        model.Copy = text => Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
        model.SaveAs = async name => (await StorageProvider.SaveFilePickerAsync(new() { SuggestedFileName = name, DefaultExtension = "zip" })) is { } file ? await file.OpenWriteAsync() : null;
        model.PropertyChanged += Changed;
        Show(editor);
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GalleryModel.Code)) Show(this.FindControl<TextEditor>("Editor")!);
        if (e.PropertyName is nameof(GalleryModel.Result)) this.FindControl<TextEditor>("Answer")!.Text = _model.Result;
    }

    private void Show(TextEditor editor)
    {
        editor.Text = _model.Code;
        var extension = Path.GetExtension(_model.File ?? "") is ".razor" ? ".cs" : Path.GetExtension(_model.File ?? "") is ".csproj" ? ".xml" : Path.GetExtension(_model.File ?? "");
        _colours.SetGrammar(extension.Length > 0 && _grammars.GetLanguageByExtension(extension) is { } language ? _grammars.GetScopeByLanguageId(language.Id) : null);
        editor.ScrollToHome();
    }
}
