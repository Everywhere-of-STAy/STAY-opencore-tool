using System.Collections.ObjectModel;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;

namespace OCAT.WinUI.ViewModels;

/// <summary>预设页（原 dlgPreset + Intel/AMD Quirks 建议）。</summary>
public sealed class PresetViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private QuirkPreset? _selected;
    private string _status = "选择预设并应用，可一键配置推荐的 Quirks。";

    public ObservableCollection<QuirkPreset> Presets { get; } = new();
    public QuirkPreset? SelectedPreset { get => _selected; set { SetProperty(ref _selected, value); ApplyCommand.RaiseCanExecuteChanged(); } }
    public string Status { get => _status; set => SetProperty(ref _status, value); }

    public RelayCommand ApplyCommand { get; }

    public PresetViewModel(MainViewModel main)
    {
        _main = main;
        foreach (var p in PresetService.GetAll()) Presets.Add(p);
        ApplyCommand = new RelayCommand(_ => Apply(), _ => SelectedPreset is not null && _main.HasDocument);
    }

    private void Apply()
    {
        if (SelectedPreset is null || _main.Document is null) return;
        var count = PresetService.Apply(SelectedPreset, _main.Document);
        _main.MarkDirty();
        Status = $"已应用“{SelectedPreset.Name}”：修改 {count} 项。";
    }
}

/// <summary>偏好页（原 dlgpreference）——Kext 仓库 URL 与镜像/代理持久化。</summary>
public sealed class PreferenceViewModel : ObservableObject
{
    private string _mirror = "https://github.com/";
    private string _kextRepos = string.Empty;
    private string _status = string.Empty;
    private string _proxyHost = "127.0.0.1";
    private string _proxyPort = "38457";
    private bool _proxyEnabled;
    private string _ocvalidatePath = string.Empty;
    private bool _autoBackup = true;
    private bool _autoValidate = true;
    private string _themeKey = "system";

    public string ThemeKey { get => _themeKey; set => SetProperty(ref _themeKey, value); }
    public IReadOnlyList<AppThemeService.ThemeInfo> Themes => AppThemeService.Themes;
    public string Mirror { get => _mirror; set => SetProperty(ref _mirror, value); }
    public string KextRepos { get => _kextRepos; set => SetProperty(ref _kextRepos, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public string ProxyHost { get => _proxyHost; set => SetProperty(ref _proxyHost, value); }
    public string ProxyPort { get => _proxyPort; set => SetProperty(ref _proxyPort, value); }
    public bool ProxyEnabled { get => _proxyEnabled; set => SetProperty(ref _proxyEnabled, value); }
    public string OcvalidatePath { get => _ocvalidatePath; set => SetProperty(ref _ocvalidatePath, value); }
    public bool AutoBackup { get => _autoBackup; set => SetProperty(ref _autoBackup, value); }
    public bool AutoValidate { get => _autoValidate; set => SetProperty(ref _autoValidate, value); }
    public string[] Mirrors => SyncViewModel.MirrorList;

    public RelayCommand SaveCommand { get; }
    public RelayCommand ResetReposCommand { get; }
    public RelayCommand PickOcvalidateCommand { get; }
    public RelayCommand ApplyThemeCommand { get; }

    public PreferenceViewModel()
    {
        SaveCommand = new RelayCommand(_ => Save());
        ResetReposCommand = new RelayCommand(_ => ResetRepos());
        PickOcvalidateCommand = new RelayCommand(_ => PickOcvalidate());
        ApplyThemeCommand = new RelayCommand(param => ApplyTheme(param as string ?? ThemeKey));
        Load();
    }

    private void ApplyTheme(string key)
    {
        ThemeKey = key;
        // 立即应用到窗口根节点（由 SettingsPage 注入的函数）
        ThemeRootProvider?.Invoke(ThemeKey);
        Status = $"主题已切换：{AppThemeService.Themes.FirstOrDefault(t => t.Key == key)?.Label ?? key}";
        // 持久化主题
        SaveSilently();
    }

    /// <summary>由 SettingsPage 注入：把主题 key 应用到窗口根节点。</summary>
    public static Action<string>? ThemeRootProvider { get; set; }

    private void PickOcvalidate()
    {
        var folder = FilePickerService.PickFolder("选择 ocvalidate 可执行文件所在目录");
        if (!string.IsNullOrEmpty(folder))
        {
            var exe = Path.Combine(folder, "ocvalidate.exe");
            OcvalidatePath = File.Exists(exe) ? exe : folder;
        }
    }

    private void ApplyProxy() => GitHubService.SetProxy(ProxyEnabled, ProxyHost, ProxyPort);

    private void Load()
    {
        try
        {
            Mirror = SettingsStore.GetString("Mirror") ?? "https://github.com/";
            KextRepos = SettingsStore.GetString("KextRepos") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(KextRepos)) KextRepos = DefaultRepos();
            ProxyHost = SettingsStore.GetString("ProxyHost") ?? "127.0.0.1";
            ProxyPort = SettingsStore.GetString("ProxyPort") ?? "38457";
            ProxyEnabled = SettingsStore.GetBool("ProxyEnabled");
            OcvalidatePath = SettingsStore.GetString("OcvalidatePath") ?? string.Empty;
            AutoBackup = SettingsStore.GetBool("AutoBackup", true);
            AutoValidate = SettingsStore.GetBool("AutoValidate", true);
            ThemeKey = SettingsStore.GetString("ThemeKey") ?? "system";
            ApplyProxy();
            ThemeRootProvider?.Invoke(ThemeKey);
        }
        catch { ResetRepos(); }
    }

    private void Save()
    {
        try
        {
            SaveCore();
            ApplyProxy();
            Status = "偏好设置已保存。";
        }
        catch (Exception ex) { Status = $"保存失败：{ex.Message}"; }
    }

    private void SaveSilently()
    {
        try { SaveCore(); }
        catch { /* 静默 */ }
    }

    /// <summary>只写本模块字段，保留其它模块（OC 版本等）的设置。</summary>
    private void SaveCore() => SettingsStore.Set(
        ("Mirror", Mirror), ("KextRepos", KextRepos),
        ("ProxyHost", ProxyHost), ("ProxyPort", ProxyPort), ("ProxyEnabled", ProxyEnabled),
        ("OcvalidatePath", OcvalidatePath), ("AutoBackup", AutoBackup), ("AutoValidate", AutoValidate),
        ("ThemeKey", ThemeKey));

    private void ResetRepos()
    {
        KextRepos = DefaultRepos();
        Status = "已恢复默认 Kext 仓库列表。";
    }

    private static string DefaultRepos() => string.Join("\n", new[]
    {
        "https://github.com/acidanthera/Lilu",
        "https://github.com/acidanthera/WhateverGreen",
        "https://github.com/acidanthera/AppleALC",
        "https://github.com/acidanthera/VirtualSMC",
        "https://github.com/acidanthera/OpenCorePkg",
        "https://github.com/acidanthera/MacHyperVSupport",
        "https://github.com/dortania/build-repo"
    });
}
