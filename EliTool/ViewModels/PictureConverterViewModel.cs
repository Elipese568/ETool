using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EliTool.Helpers;
using EliTool.Services;
using EliTool.Views.ControlPage.DeveloperTools;
using EliTool.Views.Dialogs.DeveloperTools;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI;

using KeyboardAcceleratorActions = System.Collections.Generic.Dictionary<(Windows.System.VirtualKeyModifiers, Windows.System.VirtualKey), System.Action>;

namespace EliTool.ViewModels;

public partial class OptionUnit : ObservableObject
{
    public enum SaveMultiplicativeType
    {
        [EliTool.Core.Common.EnumText(CultureString = "zh-hans-cn", TextString = "一倍")]
        [EliTool.Core.Common.EnumText(CultureString = "zh-cn", TextString = "一倍")]
        [EliTool.Core.Common.EnumText(CultureString = "en-us", TextString = "Original")]
        Once,
        [EliTool.Core.Common.EnumText(CultureString = "zh-hans-cn", TextString = "二倍")]
        [EliTool.Core.Common.EnumText(CultureString = "zh-cn", TextString = "二倍")]
        [EliTool.Core.Common.EnumText(CultureString = "en-us", TextString = "Double")]
        Twice,
        [EliTool.Core.Common.EnumText(CultureString = "zh-hans-cn", TextString = "四倍")]
        [EliTool.Core.Common.EnumText(CultureString = "zh-cn", TextString = "四倍")]
        [EliTool.Core.Common.EnumText(CultureString = "en-us", TextString = "Fourfold")]
        Fourth,
        [EliTool.Core.Common.EnumText(CultureString = "zh-hans-cn", TextString = "八倍")]
        [EliTool.Core.Common.EnumText(CultureString = "zh-cn", TextString = "八倍")]
        [EliTool.Core.Common.EnumText(CultureString = "en-us", TextString = "Octuple")]
        Eighth
    }

    string _name;
    public string Name
    {
        get => _name;
        set
        {
            SetProperty(ref _name, value);
            OnPropertyChanged(nameof(Name));
        }
    }

    string _nameRule;
    public string NameRule
    {
        get => _nameRule;
        set
        {
            SetProperty(ref _nameRule, value);
            OnPropertyChanged(nameof(NameRule));
        }
    }

    SaveMultiplicativeType _saveMultiplicative = SaveMultiplicativeType.Once;
    public SaveMultiplicativeType SaveMultiplicative
    {
        get => _saveMultiplicative;
        set
        {
            _saveMultiplicative = value;
            OnPropertyChanged(nameof(SaveMultiplicative));
        }
    }

    bool _nonTransparent = false;
    public bool NonTransparent
    {
        get => _nonTransparent;
        set
        {
            SetProperty(ref _nonTransparent, value);
            OnPropertyChanged(nameof(NonTransparent));
        }
    }

    Color _nonTransparentColor;
    public Color NonTransparentColor
    {
        get => _nonTransparentColor;
        set
        {
            _nonTransparentColor = value;
            OnPropertyChanged(nameof(NonTransparentColor));
        }
    }

    static int _currentUID = 0;

    int _uid;
    public int UID
    {
        get => _uid;
    }

    [RelayCommand]
    public async void EditOption()
    {
        var editer = new PictureConverterOptionEditer();
        editer.SetIn(this);

        var dresult = await DialogHelper.PageContentDialog(
            "编辑选项",
           editer,
           Primary: "确定",
           Close: "取消"
            ).ShowAsync();

        if (dresult != ContentDialogResult.Primary)
            return;

        var result = editer.Result as OptionUnit;

        Name = result.Name;
        NameRule = result.NameRule;
        SaveMultiplicative = result.SaveMultiplicative;
        NonTransparent = result.NonTransparent;
        NonTransparentColor = result.NonTransparentColor;
    }

    public string NontransparentStatusToUIGlyph(bool NonTransparent)
    {
        return NonTransparent ? "\uEC61" : "\uEB90";
    }

    public Brush NontransparentStatusToUIColor(bool NonTransparent)
    {
        return NonTransparent ? (Brush)App.Current.Resources["SystemFillColorSuccessBrush"] : (Brush)App.Current.Resources["SystemFillColorCriticalBrush"];
    }

    public OptionUnit(OptionUnit obj) : this()
    {
        Name = obj.Name;
        NameRule = obj.NameRule;
        SaveMultiplicative = obj.SaveMultiplicative;
        NonTransparent = obj.NonTransparent;
        NonTransparentColor = obj.NonTransparentColor;
    }

    public OptionUnit()
    {
        _currentUID++;
        _uid = _currentUID;
    }
}

public class PictureConverterOptions : ObservableObject
{
    public string _optionCollectionName = "Name";
    public string OptionCollectionName
    {
        get
        {
            return _optionCollectionName;
        }
        set
        {
            _optionCollectionName = value;
            OnPropertyChanged(nameof(OptionCollectionName));
        }
    }

    public ObservableCollection<OptionUnit> _optionUnits = new ObservableCollection<OptionUnit>();
    public ObservableCollection<OptionUnit> OptionUnits
    {
        get
        {
            return _optionUnits;
        }
        set
        {
            _optionUnits = value;
            OnPropertyChanged(nameof(OptionUnits));
        }
    }
}

public partial class PictureConverterViewModel : ObservableRecipient
{
    private StorageFile? _sourceFile;
    private byte[]? _clipboardImageBytes;

    public PictureConverterViewModel()
    {
        AcceleratorActions = new KeyboardAcceleratorActions
        {
            [(Windows.System.VirtualKeyModifiers.Control, Windows.System.VirtualKey.V)] = () => { _ = PastePictureAsync(); }
        };
    }

    public PictureConverterPage Page
    {
        get; set;
    }

    [ObservableProperty]
    BitmapImage picturePath = new();

    [ObservableProperty]
    static PictureConverterOptions options = new();

    [ObservableProperty]
    bool isStatusOpen;

    [ObservableProperty]
    InfoBarSeverity statusSeverity = InfoBarSeverity.Informational;

    [ObservableProperty]
    string statusTitle = string.Empty;

    [ObservableProperty]
    string statusMessage = string.Empty;

    [ObservableProperty]
    string sourceLabel = "尚未选择图片";

    [ObservableProperty]
    int selectedFormatIndex;

    public IReadOnlyList<string> OutputFormats { get; } =
        PictureOutputFormatCatalog.All.Select(definition => definition.DisplayName).ToArray();

    public OptionUnit ClickedItem
    {
        set; get;
    } = new OptionUnit();

    public KeyboardAcceleratorActions AcceleratorActions { get; set; }

    private void ShowStatus(InfoBarSeverity severity, string title, string message)
    {
        StatusSeverity = severity;
        StatusTitle = title;
        StatusMessage = message;
        IsStatusOpen = true;
    }

    [RelayCommand]
    public async Task PastePictureAsync()
    {
        try
        {
            DataPackageView package = Clipboard.GetContent();
            if (!package.Contains(StandardDataFormats.Bitmap))
            {
                ShowStatus(InfoBarSeverity.Warning, "剪贴板中没有图片", "请先复制一张图片，然后再粘贴。");
                return;
            }

            RandomAccessStreamReference? reference = await package.GetBitmapAsync();
            if (reference is null)
            {
                ShowStatus(InfoBarSeverity.Warning, "剪贴板中没有图片", "剪贴板里没有可读取的位图数据。");
                return;
            }

            byte[] bytes;
            using (IRandomAccessStreamWithContentType clipboardStream = await reference.OpenReadAsync())
            using (Stream readableStream = clipboardStream.AsStreamForRead())
            using (var memory = new MemoryStream())
            {
                await readableStream.CopyToAsync(memory);
                bytes = memory.ToArray();
            }

            if (bytes.Length == 0)
                throw new InvalidDataException("剪贴板中的图片数据为空。");

            var image = new BitmapImage();
            using (var previewStream = new MemoryStream(bytes, writable: false).AsRandomAccessStream())
            {
                await image.SetSourceAsync(previewStream);
            }

            _clipboardImageBytes = bytes;
            _sourceFile = null;
            PicturePath = image;
            SourceLabel = "当前来源：剪贴板图片";
            IsStatusOpen = false;
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "无法粘贴图片", ex.Message);
        }
    }

    [RelayCommand]
    public async Task PickPictureAsync()
    {
        try
        {
            var filepicker = new FileOpenPicker();

            filepicker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;

            filepicker.FileTypeFilter.Add(".png");
            filepicker.FileTypeFilter.Add(".jpeg");
            filepicker.FileTypeFilter.Add(".jpg");
            filepicker.FileTypeFilter.Add(".bmp");
            filepicker.FileTypeFilter.Add(".tiff");
            filepicker.FileTypeFilter.Add(".tif");
            filepicker.FileTypeFilter.Add(".heic");
            filepicker.FileTypeFilter.Add(".dib");

            filepicker.ViewMode = PickerViewMode.Thumbnail;

            WinRT.Interop.InitializeWithWindow.Initialize(filepicker, App.MainWindow.GetWindowHandle());

            StorageFile? file = await filepicker.PickSingleFileAsync();

            if (file is null)
                return;

            var image = new BitmapImage();
            using (IRandomAccessStream previewStream = await file.OpenAsync(FileAccessMode.Read))
            {
                await image.SetSourceAsync(previewStream);
            }

            _sourceFile = file;
            _clipboardImageBytes = null;
            PicturePath = image;
            SourceLabel = $"当前来源：{file.Name}";
            IsStatusOpen = false;
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "无法打开图片", ex.Message);
        }
    }

    [RelayCommand]
    public void ResetPicture()
    {
        _sourceFile = null;
        _clipboardImageBytes = null;
        PicturePath = new BitmapImage();
        SourceLabel = "尚未选择图片";
        IsStatusOpen = false;
    }

    [RelayCommand]
    public async Task ConvertAndSaveAsync()
    {
        if (_sourceFile is null && _clipboardImageBytes is null)
        {
            ShowStatus(InfoBarSeverity.Warning, "尚未选择图片", "请先点击「选取图片」或粘贴一张图片，再转换并另存。");
            return;
        }

        PictureOutputFormatDefinition format = PictureOutputFormatCatalog.GetByIndex(SelectedFormatIndex);
        string baseName = _sourceFile is not null
            ? Path.GetFileNameWithoutExtension(_sourceFile.Name)
            : "clipboard-image";
        if (string.IsNullOrWhiteSpace(baseName))
            baseName = "picture";

        try
        {
            var savePicker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                SuggestedFileName = $"{baseName}-converted"
            };
            savePicker.FileTypeChoices.Add(format.FileTypeDisplayName, new List<string> { format.FileExtension });

            WinRT.Interop.InitializeWithWindow.Initialize(savePicker, App.MainWindow.GetWindowHandle());

            StorageFile? destinationFile = await savePicker.PickSaveFileAsync();
            if (destinationFile is null)
            {
                ShowStatus(InfoBarSeverity.Informational, "已取消转换", "未选择保存位置，没有写入文件。");
                return;
            }

            ShowStatus(InfoBarSeverity.Informational, "正在转换…", $"正在将源图片编码为 {format.DisplayName} 并写入 {destinationFile.Name}。");

            // 先把源图完整读入内存并关闭源流，确保目标路径就是源文件时也不会在读取期间截断它。
            byte[] sourceBytes;
            if (_sourceFile is not null)
            {
                using IRandomAccessStream fileStream = await _sourceFile.OpenAsync(FileAccessMode.Read);
                using Stream fileNetStream = fileStream.AsStreamForRead();
                using var buffer = new MemoryStream();
                await fileNetStream.CopyToAsync(buffer);
                sourceBytes = buffer.ToArray();
            }
            else
            {
                sourceBytes = _clipboardImageBytes!;
            }

            PictureConversionResult result;
            using (var sourceStream = new MemoryStream(sourceBytes, writable: false).AsRandomAccessStream())
            {
                result = await PictureConversionService.ConvertAsync(sourceStream, format.Format, destinationFile);
            }

            string savedPath = string.IsNullOrWhiteSpace(destinationFile.Path) ? destinationFile.Name : destinationFile.Path;
            ShowStatus(InfoBarSeverity.Success, "转换成功",
                $"已保存 {format.DisplayName} 图片：{savedPath}（{result.PixelWidth} × {result.PixelHeight}，{FormatFileSize(result.OutputBytes)}）。");
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "转换失败", ex.Message);
        }
    }

    private static string FormatFileSize(ulong bytes)
    {
        if (bytes < 1024)
            return $"{bytes} 字节";
        if (bytes < 1024UL * 1024UL)
            return $"{bytes / 1024d:0.#} KB";
        if (bytes < 1024UL * 1024UL * 1024UL)
            return $"{bytes / (1024d * 1024d):0.##} MB";
        return $"{bytes / (1024d * 1024d * 1024d):0.##} GB";
    }

    [RelayCommand]
    public async Task SelectOptionsAsync()
    {
        try
        {
            var filepicker = new FileOpenPicker();

            filepicker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;

            filepicker.FileTypeFilter.Add(".conf");

            WinRT.Interop.InitializeWithWindow.Initialize(filepicker, App.MainWindow.GetWindowHandle());

            StorageFile? file = await filepicker.PickSingleFileAsync();

            if (file is null)
                return;

            string json = await FileIO.ReadTextAsync(file);
            PictureConverterOptions loadedOptions = JsonSerializer.Deserialize<PictureConverterOptions>(json)
                ?? throw new InvalidDataException("配置文件内容为空或格式不正确。");

            ContentDialog dialog = new ContentDialog();
            dialog.XamlRoot = Page.XamlRoot;
            dialog.Style = Application.Current.Resources["DefaultContentDialogStyle"] as Style;
            dialog.Title = "选择配置";
            dialog.PrimaryButtonText = "选择";
            dialog.SecondaryButtonText = "不选择";
            dialog.CloseButtonText = "取消";
            dialog.DefaultButton = ContentDialogButton.Primary;
            dialog.Content = "选择配置会覆盖原有配置，确定选择吗";

            var result = await dialog.ShowAsync();

            if (result != ContentDialogResult.Primary)
                return;

            Options = loadedOptions;
            IsStatusOpen = false;
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "读取配置失败", ex.Message);
        }
    }

    [RelayCommand]
    public void ResetOptions()
    {
        Options = new PictureConverterOptions();
    }

    [RelayCommand]
    public void RemoveOption(int UID)
    {
        var removeOption = Options.OptionUnits.FirstOrDefault(option => option.UID == UID);
        if (removeOption is not null)
            Options.OptionUnits.Remove(removeOption);
    }

    [RelayCommand]
    public async Task ChangeTitleAsync()
    {
        try
        {
            PictureConverterTitleEditer editer = new();
            editer.SetIn(Options.OptionCollectionName);
            var dresult = await DialogHelper.PageContentDialog(
                "更改名称",
               editer,
               Primary: "确定",
               Close: "取消"
                ).ShowAsync();

            if (dresult != ContentDialogResult.Primary)
                return;

            Options.OptionCollectionName = editer.Result;
        }
        catch (Exception ex)
        {
            ShowStatus(InfoBarSeverity.Error, "无法更改名称", ex.Message);
        }
    }

    [RelayCommand]
    public void AddItem()
    {
        Options.OptionUnits.Add(new OptionUnit()
        {
            Name = "Test1",
            NameRule = "$t$-$rn$ $s$",
            NonTransparent = true,
            NonTransparentColor = Microsoft.UI.Colors.Salmon
        });
    }
}
