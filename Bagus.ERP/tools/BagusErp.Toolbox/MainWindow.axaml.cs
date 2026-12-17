using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace BagusErp.Toolbox.Desktop;

public sealed partial class MainWindow : Window
{
    public MainWindow() : this(new ToolboxModel()) { }

    public MainWindow(ToolboxModel model)
    {
        InitializeComponent();
        DataContext = model;
        model.SaveFile = async (name, extension) =>
            (await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = name, DefaultExtension = extension }))?.TryGetLocalPath();
        model.OpenFile = async () =>
            (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = [new FilePickerFileType("Bagus backup") { Patterns = ["*.zip", "*.bagusbackup"] }] }))
                .FirstOrDefault()?.TryGetLocalPath();
        Closed += (_, _) => model.Dispose();
    }
}
