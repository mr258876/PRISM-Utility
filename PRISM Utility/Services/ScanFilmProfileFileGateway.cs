using System.Text;
using PRISM_Utility.Core.Contracts.Services;
using PRISM_Utility.Core.Services;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace PRISM_Utility.Services;

public sealed class ScanFilmProfileFileGateway : IScanFilmProfileFileGateway
{
    public async Task<ScanFilmProfileFileReadResult> ReadJsonAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".json");
        Initialize(picker);
        var file = await picker.PickSingleFileAsync();
        if (file is null)
            return new ScanFilmProfileFileReadResult(true, null);
        if ((await file.GetBasicPropertiesAsync()).Size > ScanFilmProfileEditStateService.MaximumFileBytes)
            throw new InvalidDataException("The configuration exceeds the maximum file size.");
        return new ScanFilmProfileFileReadResult(false, await FileIO.ReadTextAsync(file), file.Name, CreateSaveTarget(file));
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

    private static ScanFilmProfileFileWriter CreateSaveTarget(StorageFile file) => async createText =>
    {
        var name = file.Name;
        var text = createText(name);
        if (Encoding.UTF8.GetByteCount(text) > ScanFilmProfileEditStateService.MaximumFileBytes)
            throw new InvalidDataException("The configuration exceeds the maximum file size.");
        using var transaction = await file.OpenTransactedWriteAsync();
        transaction.Stream.Size = 0;
        using var writer = new DataWriter(transaction.Stream);
        writer.WriteString(text);
        await writer.StoreAsync();
        writer.DetachStream();
        await transaction.CommitAsync();
        return new ScanFilmProfileFileWriteResult(false, name);
    };

    private static void Initialize(object picker)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
    }
}
