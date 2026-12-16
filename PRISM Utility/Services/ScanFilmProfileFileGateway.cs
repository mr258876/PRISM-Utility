using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Services;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace PRISM_Utility.Services;

public sealed class ScanFilmProfileFileGateway(ScanFilmProfileFileService files) : IScanFilmProfileFileGateway
{
    public async Task<ScanFilmProfileFileReadResult> ReadJsonAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".json");
        Initialize(picker);
        var file = await picker.PickSingleFileAsync();
        if (file is null)
            return new ScanFilmProfileFileReadResult(true, null);
        using var stream = await file.OpenStreamForReadAsync();
        return new ScanFilmProfileFileReadResult(false, await files.ReadJsonAsync(stream), file.Name, CreateSaveTarget(file));
    }

    public async Task<ScanFilmProfileFileWriteResult> WriteJsonAsync(string suggestedFileName, Func<string, string> createText)
    {
        var picker = new FileSavePicker();
        picker.FileTypeChoices.Add("JSON file", new List<string> { ".json" });
        picker.SuggestedFileName = suggestedFileName;
        Initialize(picker);
        var file = await picker.PickSaveFileAsync();
        if (file is null)
            return new ScanFilmProfileFileWriteResult(true);
        var target = CreateSaveTarget(file);
        var result = await target(createText);
        return result with { SaveTarget = target };
    }

    private ScanFilmProfileFileWriter CreateSaveTarget(StorageFile file) => async createText =>
    {
        var name = file.Name;
        var text = createText(name);
        using var transaction = await file.OpenTransactedWriteAsync();
        using var stream = transaction.Stream.AsStream();
        await files.WriteJsonAsync(stream, text);
        await transaction.CommitAsync();
        return new ScanFilmProfileFileWriteResult(false, name);
    };

    private static void Initialize(object picker)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
    }
}
