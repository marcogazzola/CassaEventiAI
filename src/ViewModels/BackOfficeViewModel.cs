using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CassaEventiAI.Models;
using CassaEventiAI.Services;
using System.Collections.ObjectModel;
using System.Diagnostics;

namespace CassaEventiAI.ViewModels;

public partial class BackOfficeViewModel : BaseViewModel
{
    private readonly EventService _events;
    private readonly AuthService _auth;
    private readonly ConfigService _config;
    private readonly BackupService _backup;
    private readonly UsbService _usb;
    private readonly PrintingService _printing;
    private readonly ProductService _productService;
    private readonly ReceiptConfigService _receiptConfig;
    private readonly UpdateService _update;

    public DepartmentsViewModel Departments { get; }
    public ProductsViewModel Products { get; }
    public OperatorsViewModel Operators { get; }

    public BackOfficeViewModel(
        EventService events, ConfigService config, BackupService backup, AuthService auth,
        UsbService usb, PrintingService printing, ProductService productService, ReceiptConfigService receiptConfig, UpdateService update,
        DepartmentsViewModel departments, ProductsViewModel products,
        OperatorsViewModel operators)
    {
        _events = events; _config = config; _backup = backup; _auth = auth;
        _usb = usb; _printing = printing; _productService = productService; _receiptConfig = receiptConfig; _update = update;
        Departments = departments; Products = products;
        Operators = operators;

        LoadSettings();
        LoadPaymentMethods();
        LoadReceiptConfig();
        LoadEventInfo();
        Departments.Load();
        Products.Load();
        Operators.Load();
    }

    // ── Event info ────────────────────────────────────────────────────────

    public event Action? EventArchived;
    public event Action? EventRestored;

    [ObservableProperty] private string _activeEventName = string.Empty;
    [ObservableProperty] private string _activeDbPath = string.Empty;
    [ObservableProperty] private string _newEventName = string.Empty;
    [ObservableProperty] private ObservableCollection<BackupInfo> _backups = [];
    [ObservableProperty] private bool _hasBackups;

    public bool IsAdmin => _auth.IsAdmin;
    public bool CatalogReplaced { get; private set; }

    private void LoadEventInfo()
    {
        ActiveEventName = App.CurrentSettings.ActiveEventName;
        ActiveDbPath = App.CurrentSettings.ActiveDbPath;
        Backups = new(_backup.GetBackupsForCurrentEvent());
        HasBackups = Backups.Count > 0;
    }

    [RelayCommand]
    private void CreateNewEvent()
    {
        if (string.IsNullOrWhiteSpace(NewEventName)) { ShowError("Inserisci il nome dell'evento."); return; }
        if (!Confirm($"Creare il nuovo evento \"{NewEventName}\"?")) return;
        _events.CreateNewEvent(NewEventName);
        NewEventName = string.Empty;
        LoadEventInfo();
        StatusMessage = $"Evento creato.";
    }

    [RelayCommand]
    private void CloseAndArchiveEvent()
    {
        if (!Confirm("Chiudere e archiviare l'evento corrente?\nIl database verrà rinominato e spostato nell'archivio.")) return;
        _events.CloseAndArchive();
        EventArchived?.Invoke();
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        if (!_auth.IsAdmin) return;

        try
        {
            var backupFolder = _config.GetBackupsFolder();
            var folder = System.IO.Directory.GetParent(backupFolder)?.FullName ?? backupFolder;
            System.IO.Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError($"Impossibile aprire la cartella principale dei dati.\n\n{ex.Message}");
        }
    }

    [RelayCommand]
    private void RestoreBackup(BackupInfo backup)
    {
        if (!Confirm($"Ripristinare il backup del {backup.Date:dd/MM/yyyy HH:mm}?\nI dati correnti dell'evento verranno sostituiti.")) return;
        _events.RestoreFromBackup(backup.Path);
        EventRestored?.Invoke();
    }

    // ── Settings ──────────────────────────────────────────────────────────

    [ObservableProperty] private bool _printerEnabled;
    [ObservableProperty] private string _selectedPrinter = string.Empty;
    [ObservableProperty] private ObservableCollection<string> _availablePrinters = [];
    [ObservableProperty] private bool _showTotalInFooter;
    [ObservableProperty] private bool _showOrderSummary = true;
    [ObservableProperty] private bool _kioskMode;
    [ObservableProperty] private bool _autoBackupEnabled;
    [ObservableProperty] private int _autoBackupIntervalMinutes = 30;

    private void LoadSettings()
    {
        var s = App.CurrentSettings;
        PrinterEnabled = s.PrinterEnabled;
        AvailablePrinters = new(_printing.GetInstalledPrinters());
        if (string.IsNullOrWhiteSpace(s.PrinterName))
            SelectedPrinter = AvailablePrinters.FirstOrDefault() ?? string.Empty;
        else
            SelectedPrinter = AvailablePrinters.Contains(s.PrinterName) ? s.PrinterName : AvailablePrinters.FirstOrDefault() ?? string.Empty;
        ShowTotalInFooter = s.ShowTotalInFooter; ShowOrderSummary = s.ShowOrderSummary; KioskMode = s.KioskMode;
        AutoBackupEnabled = s.AutoBackupEnabled;
        AutoBackupIntervalMinutes = s.AutoBackupIntervalMinutes;
    }

    [RelayCommand]
    private void SaveSettings()
    {
        var s = App.CurrentSettings;
        s.PrinterEnabled = PrinterEnabled; s.PrinterName = SelectedPrinter;
        s.ShowTotalInFooter = ShowTotalInFooter; s.ShowOrderSummary = ShowOrderSummary; s.KioskMode = KioskMode;
        s.AutoBackupEnabled = AutoBackupEnabled; s.AutoBackupIntervalMinutes = AutoBackupIntervalMinutes;
        _config.SaveAppSettings(s);
        _backup.Restart();
        StatusMessage = "Impostazioni salvate.";
    }

    // ── Payment methods ───────────────────────────────────────────────────

    [ObservableProperty] private ObservableCollection<PaymentMethod> _paymentMethods = [];

    private void LoadPaymentMethods() => PaymentMethods = new(_config.LoadPaymentMethods());

    [RelayCommand]
    private void AddPaymentMethod()
        => PaymentMethods.Add(new PaymentMethod { Key = $"method{PaymentMethods.Count + 1}", Label = "Nuovo", IsActive = true, SortOrder = PaymentMethods.Count });

    [RelayCommand] private void RemovePaymentMethod(PaymentMethod pm) => PaymentMethods.Remove(pm);

    [RelayCommand]
    private void SavePaymentMethods()
    {
        _config.SavePaymentMethods([.. PaymentMethods]);
        StatusMessage = "Metodi di pagamento salvati.";
    }

    // ── Receipt config ────────────────────────────────────────────────────

    [ObservableProperty] private string _receiptHeader = string.Empty;
    [ObservableProperty] private string _receiptFooter = string.Empty;
    [ObservableProperty] private string _extraFooterText = string.Empty;
    [ObservableProperty] private bool _extraFooterEnabled;
    [ObservableProperty] private bool _extraFooterOnlyFirst = true;
    [ObservableProperty] private bool _printOperator = true;
    [ObservableProperty] private bool _printFiscalReceipt = true;
    [ObservableProperty] private bool _printPrices = true;
    [ObservableProperty] private bool _printDeptSubtotals;

    private void LoadReceiptConfig()
    {
        var c = _receiptConfig.Load();
        ReceiptHeader = c.HeaderText; ReceiptFooter = c.FooterText;
        ExtraFooterText = c.ExtraFooterText;
        ExtraFooterEnabled = c.ExtraFooterEnabled;
        ExtraFooterOnlyFirst = c.ExtraFooterOnlyFirst;
        PrintFiscalReceipt = c.PrintFiscalReceipt;
        PrintOperator = c.PrintOperator;
        PrintPrices = c.PrintPrices; PrintDeptSubtotals = c.PrintDepartmentSubtotals;
    }

    [RelayCommand]
    private void SaveReceiptConfig()
    {
        var config = _receiptConfig.Load();
        config.HeaderText = ReceiptHeader;
        config.FooterText = ReceiptFooter;
        config.ExtraFooterText = ExtraFooterText;
        config.ExtraFooterEnabled = ExtraFooterEnabled;
        config.ExtraFooterOnlyFirst = ExtraFooterOnlyFirst;
        config.PrintFiscalReceipt = PrintFiscalReceipt;
        config.PrintOperator = PrintOperator;
        config.PrintPrices = PrintPrices;
        config.PrintDepartmentSubtotals = PrintDeptSubtotals;
        _receiptConfig.Save(config);
        StatusMessage = "Configurazione scontrino salvata.";
    }

    [ObservableProperty] private ObservableCollection<ChangelogEntry> _changelog = [];
    [ObservableProperty] private bool _isChangelogLoaded;
    [ObservableProperty] private string _latestVersion = "unknown";

    public async Task LoadChangelogAsync()
    {
        if (IsChangelogLoaded) return;
        try
        {
            var (version, entries) = await _update.GetChangelogAsync();
            LatestVersion = version;
            Changelog = new(entries);
        }
        catch
        {
            LatestVersion = UpdateService.CurrentVersionString;
            Changelog = new()
            {
                new ChangelogEntry
                {
                    Hash = string.Empty,
                    Date = DateTime.Now,
                    Message = "Il changelog sarà disponibile quando ci sarà connessione internet."
                }
            };
        }
        IsChangelogLoaded = true;
    }

    // ── Printer test ──────────────────────────────────────────────────────

    [RelayCommand] private void TestPrint() { _printing.PrintTestPage(); StatusMessage = "Pagina di test inviata."; }

    // ── Backup ────────────────────────────────────────────────────────────

    [RelayCommand]
    private void RunManualBackup()
    {
        var p = _backup.RunBackup();
        if (string.IsNullOrEmpty(p)) { StatusMessage = "Nessun evento attivo."; return; }
        LoadEventInfo();
        StatusMessage = $"Backup: {System.IO.Path.GetFileName(p)}";
    }

    // ── Catalog import/export ─────────────────────────────────────────────

    [RelayCommand]
    private void ExportCatalog()
    {
        if (!_auth.IsAdmin) return;

        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Esporta catalogo",
                Filter = "File JSON (*.json)|*.json",
                DefaultExt = ".json",
                FileName = "catalogo.json"
            };
            if (dialog.ShowDialog() != true) return;

            _productService.ExportCatalog(dialog.FileName);
            StatusMessage = "Catalogo esportato.";
            System.Windows.MessageBox.Show("Catalogo esportato correttamente.", "Esportazione catalogo",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShowError($"Impossibile esportare il catalogo.\n\n{ex.Message}");
        }
    }

    [RelayCommand]
    private void ImportCatalog()
    {
        if (!_auth.IsAdmin) return;

        try
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Importa catalogo",
                Filter = "File JSON (*.json)|*.json",
                DefaultExt = ".json"
            };
            if (dialog.ShowDialog() != true) return;

            var confirmation = System.Windows.MessageBox.Show(
                "L'importazione sostituirà tutti i reparti e gli articoli dell'evento corrente, incluse le quantità di stock, e svuoterà il carrello. Le modifiche non salvate saranno annullate.\n\nGli ID degli articoli importati vengono mantenuti: verifica che corrispondano a quelli delle vendite esistenti, per evitare errori nello stock in caso di storno.\n\nContinuare?",
                "Conferma importazione catalogo", System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No);
            if (confirmation != System.Windows.MessageBoxResult.Yes) return;

            _productService.ImportCatalog(dialog.FileName);
            CatalogReplaced = true;
            Departments.CancelCommand.Execute(null);
            Products.CancelCommand.Execute(null);
            Departments.Selected = null;
            Products.Selected = null;
            Products.EditSelectedDept = null;
            Products.FilterDept = null;
            Departments.Load();
            Products.Load();
            StatusMessage = "Catalogo importato.";
            System.Windows.MessageBox.Show("Catalogo importato correttamente.", "Importazione catalogo",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShowError($"Impossibile importare il catalogo.\n\n{ex.Message}");
        }
    }

    [RelayCommand]
    private void BackupToUsb()
    {
        var d = _usb.GetFirstUsb();
        if (d == null) { ShowError("Nessuna chiavetta USB trovata."); return; }
        _backup.BackupToUsb(d.RootDirectory.FullName);
        StatusMessage = $"Backup copiato su {d.Name}.";
    }

    // ── USB config ────────────────────────────────────────────────────────

    [RelayCommand]
    private void ExportConfigToUsb()
    {
        var d = _usb.GetFirstUsb();
        if (d == null) { ShowError("Nessuna chiavetta USB trovata."); return; }
        try
        {
            _config.ExportToUsb(d.RootDirectory.FullName);
            var folder = System.IO.Path.Combine(d.RootDirectory.FullName, "CassaEventiAIConfig");
            _productService.ExportCatalog(System.IO.Path.Combine(folder, "catalogo.json"));
            _receiptConfig.ExportJson(System.IO.Path.Combine(folder, "receipt_config.json"));
            StatusMessage = $"Configurazione e catalogo esportati su {d.Name}.";
        }
        catch (Exception ex) { ShowError($"Impossibile esportare la configurazione.\n\n{ex.Message}"); }
    }

    [RelayCommand]
    private void ImportConfigFromUsb()
    {
        var d = _usb.GetFirstUsb();
        if (d == null) { ShowError("Nessuna chiavetta USB trovata."); return; }
        if (!Confirm("Sovrascrivere la configurazione corrente, incluse le impostazioni scontrino, e l'eventuale catalogo dell'evento con quelli della chiavetta? Se il catalogo viene sostituito, il carrello sarà svuotato. Gli ID degli articoli devono corrispondere a quelli delle vendite esistenti per evitare errori nello stock in caso di storno.")) return;
        try
        {
            var folder = System.IO.Path.Combine(d.RootDirectory.FullName, "CassaEventiAIConfig");
            var catalog = System.IO.Path.Combine(folder, "catalogo.json");
            var departments = System.IO.Path.Combine(folder, "departments.json");
            var products = System.IO.Path.Combine(folder, "products.json");
            if (System.IO.File.Exists(catalog))
            {
                _productService.ImportCatalog(catalog);
                CatalogReplaced = true;
            }
            else if (System.IO.File.Exists(departments) && System.IO.File.Exists(products))
            {
                _productService.ImportLegacyCatalog(departments, products);
                CatalogReplaced = true;
            }
            else if (System.IO.File.Exists(departments) || System.IO.File.Exists(products))
                throw new InvalidOperationException("La chiavetta deve contenere entrambi i file legacy di reparti e articoli.");
            var receipt = System.IO.Path.Combine(folder, "receipt_config.json");
            if (System.IO.File.Exists(receipt)) _receiptConfig.ImportJson(receipt);
            _config.ImportFromUsb(d.RootDirectory.FullName);
            Departments.CancelCommand.Execute(null); Products.CancelCommand.Execute(null);
            Departments.Load(); Products.FilterDept = null; Products.Load();
            LoadReceiptConfig();
            StatusMessage = "Configurazione importata.";
        }
        catch (Exception ex) { ShowError($"Impossibile importare la configurazione.\n\n{ex.Message}"); }
    }
}
