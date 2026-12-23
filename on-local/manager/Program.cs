using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BackupManager;

internal sealed class AppConfig
{
    [JsonPropertyName("output_dir")] public string OutputDir { get; set; } = "backups";
    [JsonPropertyName("databases")] public List<Database> Databases { get; set; } = [];
}

internal sealed class Database
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("host")] public string Host { get; set; } = "";
    [JsonPropertyName("username")] public string Username { get; set; } = "";
    [JsonPropertyName("password")] public string Password { get; set; } = "";
    [JsonPropertyName("server_url")] public string ServerUrl { get; set; } = "";
    [JsonPropertyName("token")] public string Token { get; set; } = "";
}

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 1 && args[0].Equals("--run-backup", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = ScheduledRun.Execute();
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

internal sealed class MainForm : Form
{
    private readonly string configPath = Path.Combine(AppContext.BaseDirectory, "config.json");
    private readonly string logPath = Path.Combine(AppContext.BaseDirectory, "backup-manager.log");
    private AppConfig config = new();
    private readonly ListBox databases = new();
    private readonly DataGridView history = new();
    private readonly Label status = new();
    private readonly Label count = new();
    private readonly Button editButton = new();
    private readonly Button removeButton = new();

    private static readonly Color Ink = Color.FromArgb(30, 42, 59);
    private static readonly Color Muted = Color.FromArgb(106, 121, 140);
    private static readonly Color Accent = Color.FromArgb(17, 128, 121);
    private static readonly Color Canvas = Color.FromArgb(242, 246, 249);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public MainForm()
    {
        Text = "پشتیبان‌بان | مدیریت پشتیبان دیتابیس";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(920, 620);
        Size = new Size(1120, 730);
        BackColor = Canvas;
        ForeColor = Ink;
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Font = new Font("Segoe UI", 10F);
        BuildLayout();
        LoadConfig();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(22), BackColor = Canvas };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 95));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        Controls.Add(root);

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Canvas };
        var title = new Label { Text = "پشتیبان‌بان", Font = new Font("Segoe UI", 23, FontStyle.Bold), ForeColor = Ink, AutoSize = true, Location = new Point(0, 2) };
        var subtitle = new Label { Text = "مدیریت اتصال‌ها و مرور نسخه‌های پشتیبان", Font = new Font("Segoe UI", 10), ForeColor = Muted, AutoSize = true, Location = new Point(3, 53) };
        header.Controls.Add(title); header.Controls.Add(subtitle);
        count.Text = ""; count.AutoSize = true; count.Font = new Font("Segoe UI", 10, FontStyle.Bold); count.ForeColor = Accent;
        header.Controls.Add(count); header.Resize += (_, _) => count.Location = new Point(header.ClientSize.Width - count.Width - 6, 28);
        root.Controls.Add(header, 0, 0);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Canvas };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
        root.Controls.Add(body, 0, 1);

        var dbCard = Card(); dbCard.Margin = new Padding(0, 0, 12, 0); body.Controls.Add(dbCard, 0, 0);
        var dbLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(16), BackColor = Color.White };
        dbLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); dbLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); dbLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        dbCard.Controls.Add(dbLayout);
        var dbTitle = new Label { Text = "پایگاه‌های داده", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 13, FontStyle.Bold), ForeColor = Ink, TextAlign = ContentAlignment.MiddleRight };
        dbLayout.Controls.Add(dbTitle, 0, 0);
        databases.Dock = DockStyle.Fill; databases.BorderStyle = BorderStyle.None; databases.Font = new Font("Segoe UI", 11); databases.BackColor = Color.White; databases.IntegralHeight = false;
        databases.SelectedIndexChanged += (_, _) => { UpdateButtons(); RefreshHistory(); };
        dbLayout.Controls.Add(databases, 0, 1);
        var dbActions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 9, 0, 0), BackColor = Color.White };
        var add = Button("افزودن", Accent); add.Click += (_, _) => EditDatabase(null);
        editButton.Text = "ویرایش"; StyleButton(editButton, Color.FromArgb(232, 239, 243)); editButton.ForeColor = Ink; editButton.Click += (_, _) => EditDatabase(SelectedDatabase());
        removeButton.Text = "حذف"; StyleButton(removeButton, Color.FromArgb(252, 235, 234)); removeButton.ForeColor = Color.FromArgb(165, 67, 60); removeButton.Click += (_, _) => RemoveDatabase();
        dbActions.Controls.Add(add); dbActions.Controls.Add(editButton); dbActions.Controls.Add(removeButton); dbLayout.Controls.Add(dbActions, 0, 2);

        var historyCard = Card(); historyCard.Margin = new Padding(12, 0, 0, 0); body.Controls.Add(historyCard, 1, 0);
        var histLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(16), BackColor = Color.White };
        histLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42)); histLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); histLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54)); historyCard.Controls.Add(histLayout);
        var histHeader = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        var histTitle = new Label { Text = "نسخه‌های پشتیبان", Dock = DockStyle.Left, Width = 220, Font = new Font("Segoe UI", 13, FontStyle.Bold), ForeColor = Ink, TextAlign = ContentAlignment.MiddleRight };
        var refresh = Button("تازه‌سازی", Color.FromArgb(232, 239, 243)); refresh.ForeColor = Ink; refresh.Dock = DockStyle.Right; refresh.Click += (_, _) => RefreshHistory();
        histHeader.Controls.Add(refresh); histHeader.Controls.Add(histTitle); histLayout.Controls.Add(histHeader, 0, 0);
        history.Dock = DockStyle.Fill; history.ReadOnly = true; history.AllowUserToAddRows = false; history.AllowUserToDeleteRows = false; history.AllowUserToResizeRows = false; history.RowHeadersVisible = false; history.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill; history.SelectionMode = DataGridViewSelectionMode.FullRowSelect; history.MultiSelect = false; history.BackgroundColor = Color.White; history.BorderStyle = BorderStyle.None; history.GridColor = Color.FromArgb(233, 238, 242); history.RightToLeft = RightToLeft.Yes; history.Font = new Font("Segoe UI", 9.5F); history.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.FromArgb(246, 249, 251), ForeColor = Muted, Font = new Font("Segoe UI", 9, FontStyle.Bold), Alignment = DataGridViewContentAlignment.MiddleRight }; history.EnableHeadersVisualStyles = false; history.RowTemplate.Height = 36;
        history.Columns.Add("date", "تاریخ شمسی"); history.Columns.Add("name", "نام فایل"); history.Columns.Add("size", "حجم");
        histLayout.Controls.Add(history, 0, 1);
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 9, 0, 0), BackColor = Color.White };
        var run = Button("گرفتن پشتیبان", Accent); run.Width = 150; run.Click += async (_, _) => await RunBackup();
        var schedule = Button("زمان‌بندی خودکار", Color.FromArgb(53, 91, 133)); schedule.Width = 145; schedule.Click += (_, _) => { using var form = new ScheduleForm(); form.ShowDialog(this); };
        var open = Button("بازکردن پوشه", Color.FromArgb(232, 239, 243)); open.ForeColor = Ink; open.Click += (_, _) => OpenBackupFolder();
        bottom.Controls.Add(run); bottom.Controls.Add(schedule); bottom.Controls.Add(open); histLayout.Controls.Add(bottom, 0, 2);

        status.Dock = DockStyle.Fill; status.TextAlign = ContentAlignment.MiddleRight; status.ForeColor = Muted; status.Font = new Font("Segoe UI", 9); root.Controls.Add(status, 0, 2);
    }

    private static Panel Card() => new() { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(1) };
    private static Button Button(string text, Color color) { var b = new Button { Text = text, Width = 90, Height = 36, FlatStyle = FlatStyle.Flat, BackColor = color, ForeColor = Color.White, Font = new Font("Segoe UI", 9, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(5, 0, 0, 0) }; StyleButton(b, color); return b; }
    private static void StyleButton(Button b, Color color) { b.Height = 36; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; b.BackColor = color; b.Font = new Font("Segoe UI", 9, FontStyle.Bold); b.Cursor = Cursors.Hand; }

    private void LoadConfig()
    {
        try { if (File.Exists(configPath)) config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(configPath), JsonOptions) ?? new(); else config = new(); FillDatabases(); SetStatus($"فایل تنظیمات: {configPath}"); }
        catch (Exception ex) { ReportError("خواندن تنظیمات ناموفق بود", "خواندن config.json ممکن نشد.", ex); }
    }
    private void SaveConfig()
    {
        var temp = configPath + ".tmp"; File.WriteAllText(temp, JsonSerializer.Serialize(config, JsonOptions)); File.Move(temp, configPath, true); FillDatabases();
    }
    private void FillDatabases(string? select = null)
    {
        databases.Items.Clear(); foreach (var db in config.Databases) databases.Items.Add(db.Name);
        count.Text = $"{config.Databases.Count} اتصال";
        if (select != null) databases.SelectedItem = select; else if (databases.Items.Count > 0 && databases.SelectedIndex < 0) databases.SelectedIndex = 0;
        UpdateButtons(); RefreshHistory();
    }
    private Database? SelectedDatabase() => databases.SelectedIndex >= 0 && databases.SelectedIndex < config.Databases.Count ? config.Databases[databases.SelectedIndex] : null;
    private void UpdateButtons() { editButton.Enabled = SelectedDatabase() != null; removeButton.Enabled = SelectedDatabase() != null; }
    private void SetStatus(string text) => status.Text = text;
    private void ReportError(string title, string details, Exception? exception = null)
    {
        var fullText = details;
        if (exception is not null) fullText += Environment.NewLine + Environment.NewLine + exception;
        var entry = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {title}{Environment.NewLine}{fullText}{Environment.NewLine}{new string('-', 72)}{Environment.NewLine}";
        string? logIssue = null;
        try { File.AppendAllText(logPath, entry, new UTF8Encoding(false)); }
        catch (Exception logException) { logIssue = $"ذخیرهٔ لاگ در {logPath} ناموفق بود: {logException.Message}"; }
        if (logIssue is not null) fullText += Environment.NewLine + Environment.NewLine + logIssue;
        using var dialog = new ErrorDialog(title, fullText, logPath);
        dialog.ShowDialog(this);
    }

    private void EditDatabase(Database? source)
    {
        using var form = new DatabaseForm(source);
        if (form.ShowDialog(this) != DialogResult.OK || form.Result is null) return;
        if (source is null) config.Databases.Add(form.Result); else { var i = config.Databases.IndexOf(source); config.Databases[i] = form.Result; }
        try { SaveConfig(); SetStatus("تنظیمات ذخیره شد."); } catch (Exception ex) { ReportError("ذخیرهٔ تنظیمات ناموفق بود", "تغییرات در config.json ذخیره نشد.", ex); }
    }
    private void RemoveDatabase()
    {
        var db = SelectedDatabase(); if (db is null) return;
        if (MessageBox.Show(this, $"اتصال «{db.Name}» از فایل تنظیمات حذف شود؟ فایل‌های پشتیبان محلی حذف نمی‌شوند.", "تأیید حذف", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        config.Databases.Remove(db); try { SaveConfig(); SetStatus("اتصال حذف شد."); } catch (Exception ex) { ReportError("ذخیرهٔ تنظیمات ناموفق بود", "اتصال حذف شد، اما تغییرات در config.json ذخیره نشد.", ex); }
    }

    private string OutputRoot() => Path.IsPathRooted(config.OutputDir) ? config.OutputDir : Path.Combine(AppContext.BaseDirectory, config.OutputDir);
    private static string SafeName(string s) { var invalid = Path.GetInvalidFileNameChars(); var result = new string(s.Select(c => invalid.Contains(c) || !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.') ? '_' : c).ToArray()).Trim('.', '_'); return string.IsNullOrEmpty(result) ? "database" : result; }
    private void RefreshHistory()
    {
        history.Rows.Clear(); var db = SelectedDatabase(); if (db is null) return;
        var folder = Path.Combine(OutputRoot(), SafeName(db.Name));
        if (!Directory.Exists(folder)) return;
        var files = new DirectoryInfo(folder).GetFiles("*.sql.gz").OrderByDescending(f => f.LastWriteTime).ToList();
        foreach (var file in files) history.Rows.Add(ExtractDate(file.Name), file.Name, FormatSize(file.Length));
    }
    private static string ExtractDate(string file)
    {
        var match = System.Text.RegularExpressions.Regex.Match(file, @"-(\d{4})(\d{2})(\d{2})-(\d{2})(\d{2})(\d{2})\.sql\.gz$");
        if (!match.Success) return "—";
        var raw = $"{match.Groups[1]} / {match.Groups[2]} / {match.Groups[3]}   {match.Groups[4]}:{match.Groups[5]}:{match.Groups[6]}";
        const string persian = "۰۱۲۳۴۵۶۷۸۹";
        return string.Concat(raw.Select(c => char.IsAsciiDigit(c) ? persian[c - '0'] : c));
    }
    private static string FormatSize(long n) => n < 1024 ? $"{n} بایت" : n < 1024 * 1024 ? $"{n / 1024.0:F1} کیلوبایت" : $"{n / 1024.0 / 1024:F1} مگابایت";
    private void OpenBackupFolder()
    {
        var db = SelectedDatabase(); if (db is null) return;
        try { var folder = Path.Combine(OutputRoot(), SafeName(db.Name)); Directory.CreateDirectory(folder); Process.Start(new ProcessStartInfo("explorer.exe", folder) { UseShellExecute = true }); }
        catch (Exception ex) { ReportError("بازکردن پوشه ناموفق بود", "پوشهٔ پشتیبان این دیتابیس باز نشد.", ex); }
    }
    private async Task RunBackup()
    {
        if (config.Databases.Count == 0) { MessageBox.Show(this, "ابتدا یک دیتابیس اضافه کنید.", "اطلاع", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        var exe = Path.Combine(AppContext.BaseDirectory, "backup-client.exe");
        if (!File.Exists(exe)) { ReportError("کلاینت پشتیبان پیدا نشد", "فایل backup-client.exe باید کنار BackupManager.exe باشد."); return; }
        string? configTemp = null;
        SetStatus("در حال دریافت نسخه‌های پشتیبان…"); UseWaitCursor = true;
        try
        {
            configTemp = configPath + ".run.json"; File.WriteAllText(configTemp, JsonSerializer.Serialize(config, JsonOptions), new UTF8Encoding(false));
            var psi = new ProcessStartInfo(exe) { WorkingDirectory = AppContext.BaseDirectory, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false) };
            psi.ArgumentList.Add(configTemp);
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("اجرای کلاینت ممکن نشد.");
            var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync(); await process.WaitForExitAsync();
            var output = (await stdout + " " + await stderr).Trim(); RefreshHistory();
            if (process.ExitCode == 0) { SetStatus("پشتیبان‌گیری کامل شد. فایل‌ها بررسی و روی این دستگاه ذخیره شدند."); MessageBox.Show(this, string.IsNullOrWhiteSpace(output) ? "پشتیبان‌گیری با موفقیت انجام شد." : output, "پایان پشتیبان‌گیری", MessageBoxButtons.OK, MessageBoxIcon.Information); }
            else { SetStatus("پشتیبان‌گیری با خطا روبه‌رو شد."); ReportError("پشتیبان‌گیری ناموفق بود", string.IsNullOrWhiteSpace(output) ? $"کلاینت با کد خروج {process.ExitCode} تمام شد و متنی برنگرداند." : $"کد خروج کلاینت: {process.ExitCode}{Environment.NewLine}{Environment.NewLine}{output}"); }
        }
        catch (Exception ex) { SetStatus("اجرای پشتیبان‌گیری ناموفق بود."); ReportError("اجرای پشتیبان‌گیری ناموفق بود", "برنامه نتوانست کلاینت را اجرا یا پیکربندی موقت را آماده کند.", ex); }
        finally { UseWaitCursor = false; if (configTemp is not null) try { File.Delete(configTemp); } catch { } }
    }
}

internal sealed class ErrorDialog : Form
{
    public ErrorDialog(string title, string details, string logPath)
    {
        Text = title; StartPosition = FormStartPosition.CenterParent; MinimumSize = new Size(620, 360); Size = new Size(760, 470); RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; BackColor = Color.White; Font = new Font("Segoe UI", 10); ShowInTaskbar = false;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 3, BackColor = Color.White };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); Controls.Add(root);
        var heading = new Label { Text = "جزئیات خطا", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 12, FontStyle.Bold), ForeColor = Color.FromArgb(30, 42, 59) }; root.Controls.Add(heading, 0, 0);
        var text = new TextBox { Text = details, Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, RightToLeft = RightToLeft.No, Font = new Font("Consolas", 10), BackColor = Color.FromArgb(247, 249, 251), BorderStyle = BorderStyle.FixedSingle, HideSelection = false }; root.Controls.Add(text, 0, 1);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 10, 0, 0) };
        var copy = new Button { Text = "کپی متن خطا", Width = 125, Height = 36, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(17, 128, 121), ForeColor = Color.White, Font = new Font("Segoe UI", 9, FontStyle.Bold), Margin = new Padding(5, 0, 0, 0) };
        copy.FlatAppearance.BorderSize = 0; copy.Click += (_, _) => { try { Clipboard.SetText(details); copy.Text = "کپی شد"; } catch (Exception ex) { MessageBox.Show(this, "کپی در کلیپ‌بورد انجام نشد: " + ex.Message, "خطا", MessageBoxButtons.OK, MessageBoxIcon.Error); } };
        var close = new Button { Text = "بستن", Width = 85, Height = 36, DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(232, 239, 243), ForeColor = Color.FromArgb(30, 42, 59), Margin = new Padding(5, 0, 0, 0) }; close.FlatAppearance.BorderSize = 0;
        var log = new Label { Text = "فایل لاگ: " + logPath, Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleRight, ForeColor = Color.FromArgb(106, 121, 140), Font = new Font("Segoe UI", 8.5F) };
        actions.Controls.Add(copy); actions.Controls.Add(close); actions.Controls.Add(log); root.Controls.Add(actions, 0, 2); CancelButton = close;
    }
}

internal static class ScheduledRun
{
    private static readonly string LogPath = Path.Combine(AppContext.BaseDirectory, "backup-manager.log");
    private static readonly string TaskName = "HostingDbBackup-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToUpperInvariant())))[..10];

    public static string WindowsTaskName => TaskName;

    public static void WriteLog(string title, string details)
    {
        try { File.AppendAllText(LogPath, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {title}{Environment.NewLine}{details}{Environment.NewLine}{new string('-', 72)}{Environment.NewLine}", new UTF8Encoding(false)); }
        catch { }
    }

    public static int Execute() => ExecuteAsync().GetAwaiter().GetResult();

    private static async Task<int> ExecuteAsync()
    {
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        var config = Path.Combine(AppContext.BaseDirectory, "config.json");
        var client = Path.Combine(AppContext.BaseDirectory, "backup-client.exe");
        if (!File.Exists(config) || !File.Exists(client))
        {
            var message = !File.Exists(config) ? $"config.json پیدا نشد: {config}" : $"backup-client.exe پیدا نشد: {client}";
            WriteLog("اجرای زمان‌بندی‌شده ناموفق بود", message);
            return 1;
        }
        try
        {
            var psi = new ProcessStartInfo(client) { WorkingDirectory = AppContext.BaseDirectory, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false) };
            psi.ArgumentList.Add(config);
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("اجرای backup-client.exe ممکن نشد.");
            var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync(); await process.WaitForExitAsync();
            var output = (await stdout + Environment.NewLine + await stderr).Trim();
            if (process.ExitCode != 0) WriteLog("اجرای زمان‌بندی‌شده ناموفق بود", $"Exit code: {process.ExitCode}{Environment.NewLine}{output}");
            else WriteLog("اجرای زمان‌بندی‌شده کامل شد", output);
            return process.ExitCode;
        }
        catch (Exception ex) { WriteLog("اجرای زمان‌بندی‌شده ناموفق بود", ex.ToString()); return 1; }
    }
}

internal sealed class ScheduleForm : Form
{
    private readonly ComboBox cadence = new();
    private readonly ComboBox day = new();
    private readonly DateTimePicker time = new();
    private readonly Label state = new();

    public ScheduleForm()
    {
        Text = "زمان‌بندی پشتیبان‌گیری خودکار"; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; BackColor = Color.White; Font = new Font("Segoe UI", 10); ClientSize = new Size(530, 330);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 2, RowCount = 5, BackColor = Color.White };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); Controls.Add(root);
        cadence.DropDownStyle = ComboBoxStyle.DropDownList; cadence.Dock = DockStyle.Fill; cadence.Items.AddRange(["روزانه", "هفتگی"]); cadence.SelectedIndex = 0; cadence.SelectedIndexChanged += (_, _) => day.Enabled = cadence.SelectedIndex == 1;
        day.DropDownStyle = ComboBoxStyle.DropDownList; day.Dock = DockStyle.Fill; day.Items.AddRange(["شنبه", "یکشنبه", "دوشنبه", "سه‌شنبه", "چهارشنبه", "پنجشنبه", "جمعه"]); day.SelectedIndex = 0;
        time.Format = DateTimePickerFormat.Custom; time.CustomFormat = "HH:mm"; time.ShowUpDown = true; time.Dock = DockStyle.Left; time.Width = 150; time.Value = DateTime.Today.AddHours(2);
        AddField(root, "تکرار", cadence, 0); AddField(root, "روز هفته", day, 1); AddField(root, "ساعت اجرا", time, 2);
        state.Text = "تسک فقط وقتی اجرا می‌شود که این حساب ویندوز وارد سیستم باشد و دستگاه روشن باشد."; state.Dock = DockStyle.Fill; state.ForeColor = Color.FromArgb(106, 121, 140); state.Font = new Font("Segoe UI", 9); state.TextAlign = ContentAlignment.MiddleRight; root.Controls.Add(state, 0, 3); root.SetColumnSpan(state, 2);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 8, 0, 0) };
        var save = new Button { Text = "ثبت زمان‌بندی", Width = 125, Height = 36, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(17, 128, 121), ForeColor = Color.White, Font = new Font("Segoe UI", 9, FontStyle.Bold), Margin = new Padding(5, 0, 0, 0) }; save.FlatAppearance.BorderSize = 0; save.Click += async (_, _) => await SaveTask();
        var remove = new Button { Text = "حذف زمان‌بندی", Width = 125, Height = 36, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(252, 235, 234), ForeColor = Color.FromArgb(165, 67, 60), Font = new Font("Segoe UI", 9, FontStyle.Bold), Margin = new Padding(5, 0, 0, 0) }; remove.FlatAppearance.BorderSize = 0; remove.Click += async (_, _) => await DeleteTask();
        var close = new Button { Text = "بستن", Width = 75, Height = 36, DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(232, 239, 243), Margin = new Padding(5, 0, 0, 0) }; close.FlatAppearance.BorderSize = 0;
        actions.Controls.Add(save); actions.Controls.Add(remove); actions.Controls.Add(close); root.Controls.Add(actions, 0, 4); root.SetColumnSpan(actions, 2); CancelButton = close;
    }

    private static void AddField(TableLayoutPanel root, string label, Control control, int row)
    {
        var caption = new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = Color.FromArgb(60, 74, 91) }; control.Margin = new Padding(0, 8, 0, 8); root.Controls.Add(caption, 0, row); root.Controls.Add(control, 1, row);
    }

    private async Task SaveTask()
    {
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "BackupManager.exe");
        if (!File.Exists(exe) || !File.Exists(Path.Combine(AppContext.BaseDirectory, "config.json")) || !File.Exists(Path.Combine(AppContext.BaseDirectory, "backup-client.exe")))
        {
            ShowError("برای زمان‌بندی، BackupManager.exe، config.json و backup-client.exe باید کنار هم باشند."); return;
        }
        var args = new List<string> { "/Create", "/TN", ScheduledRun.WindowsTaskName, "/TR", $"\"{exe}\" --run-backup", "/SC", cadence.SelectedIndex == 0 ? "DAILY" : "WEEKLY", "/ST", time.Value.ToString("HH:mm", CultureInfo.InvariantCulture), "/F", "/IT" };
        if (cadence.SelectedIndex == 1) { args.Add("/D"); args.Add(new[] { "SAT", "SUN", "MON", "TUE", "WED", "THU", "FRI" }[Math.Max(day.SelectedIndex, 0)]); }
        await RunTaskCommand(args, "ثبت زمان‌بندی ناموفق بود", "زمان‌بندی پشتیبان‌گیری ذخیره شد.");
    }

    private async Task DeleteTask()
    {
        var confirm = MessageBox.Show(this, "تسک خودکار پشتیبان‌گیری این برنامه حذف شود؟", "تأیید حذف", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;
        await RunTaskCommand(["/Delete", "/TN", ScheduledRun.WindowsTaskName, "/F"], "حذف زمان‌بندی ناموفق بود", "زمان‌بندی پشتیبان‌گیری حذف شد.");
    }

    private async Task RunTaskCommand(IEnumerable<string> args, string errorTitle, string successText)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.Unicode, StandardErrorEncoding = Encoding.Unicode };
            foreach (var arg in args) psi.ArgumentList.Add(arg);
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("اجرای Windows Task Scheduler ممکن نشد.");
            var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync(); await process.WaitForExitAsync();
            var output = (await stdout + Environment.NewLine + await stderr).Trim();
            if (process.ExitCode != 0) { ScheduledRun.WriteLog(errorTitle, $"Exit code: {process.ExitCode}{Environment.NewLine}{output}"); ShowError(string.IsNullOrWhiteSpace(output) ? $"schtasks.exe با کد {process.ExitCode} تمام شد." : output); return; }
            ScheduledRun.WriteLog("زمان‌بندی پشتیبان‌گیری", successText + Environment.NewLine + "Task: " + ScheduledRun.WindowsTaskName); MessageBox.Show(this, successText, "زمان‌بندی", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { ScheduledRun.WriteLog(errorTitle, ex.ToString()); ShowError(ex.ToString()); }
    }

    private void ShowError(string details)
    {
        using var dialog = new ErrorDialog("خطای زمان‌بندی", details, Path.Combine(AppContext.BaseDirectory, "backup-manager.log")); dialog.ShowDialog(this);
    }
}

internal sealed class DatabaseForm : Form
{
    private readonly TextBox name = Field();
    private readonly TextBox host = Field();
    private readonly TextBox username = Field();
    private readonly TextBox password = Field();
    private readonly TextBox server = Field();
    private readonly TextBox token = Field();
    public Database? Result { get; private set; }

    public DatabaseForm(Database? db)
    {
        Text = db is null ? "افزودن پایگاه داده" : "ویرایش پایگاه داده"; StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; BackColor = Color.White; Font = new Font("Segoe UI", 10); ClientSize = new Size(520, 480);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 18, 24, 18), ColumnCount = 2, RowCount = 7, BackColor = Color.White }; layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 125)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); for (var i = 0; i < 6; i++) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); Controls.Add(layout);
        Add(layout, "نام دیتابیس", name, 0); Add(layout, "میزبان دیتابیس", host, 1); Add(layout, "نام کاربری", username, 2); Add(layout, "گذرواژه", password, 3); Add(layout, "آدرس سرور", server, 4);
        var tokenPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 7, 0, 7) };
        tokenPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); tokenPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88)); tokenPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        token.Margin = new Padding(0); tokenPanel.Controls.Add(token, 0, 0);
        var generate = new Button { Text = "ساخت توکن", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(232, 239, 243), ForeColor = Color.FromArgb(30, 42, 59), Font = new Font("Segoe UI", 8.5F, FontStyle.Bold), Margin = new Padding(5, 0, 0, 0) };
        generate.FlatAppearance.BorderSize = 0; generate.Click += (_, _) => token.Text = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var copy = new Button { Text = "کپی", Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(222, 242, 237), ForeColor = Color.FromArgb(17, 110, 99), Font = new Font("Segoe UI", 9, FontStyle.Bold), Margin = new Padding(5, 0, 0, 0) };
        copy.FlatAppearance.BorderSize = 0; copy.Click += (_, _) => { if (string.IsNullOrWhiteSpace(token.Text)) { MessageBox.Show(this, "ابتدا توکن را وارد یا ایجاد کنید.", "توکن خالی است", MessageBoxButtons.OK, MessageBoxIcon.Information); return; } try { Clipboard.SetText(token.Text); MessageBox.Show(this, "توکن در کلیپ‌بورد کپی شد. آن را در BACKUP_API_TOKEN فایل .env هاست هم قرار دهید.", "کپی شد", MessageBoxButtons.OK, MessageBoxIcon.Information); } catch (Exception ex) { MessageBox.Show(this, "کپی در کلیپ‌بورد انجام نشد: " + ex.Message, "خطا", MessageBoxButtons.OK, MessageBoxIcon.Error); } };
        tokenPanel.Controls.Add(generate, 1, 0); tokenPanel.Controls.Add(copy, 2, 0);
        var tokenLabel = new Label { Text = "توکن دسترسی", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = Color.FromArgb(60, 74, 91) };
        layout.Controls.Add(tokenLabel, 0, 5); layout.Controls.Add(tokenPanel, 1, 5);
        password.UseSystemPasswordChar = true; token.UseSystemPasswordChar = true;
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Padding = new Padding(0, 12, 0, 0) };
        var save = new Button { Text = "ذخیره", Width = 100, Height = 38, DialogResult = DialogResult.None, BackColor = Color.FromArgb(17, 128, 121), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9, FontStyle.Bold) }; save.FlatAppearance.BorderSize = 0; save.Click += (_, _) => Save();
        var cancel = new Button { Text = "انصراف", Width = 95, Height = 38, DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(232, 239, 243) }; actions.Controls.Add(save); actions.Controls.Add(cancel); layout.Controls.Add(actions, 1, 6); AcceptButton = save; CancelButton = cancel;
        if (db is not null) { name.Text = db.Name; host.Text = db.Host; username.Text = db.Username; password.Text = db.Password; server.Text = db.ServerUrl; token.Text = db.Token; }
    }
    private static TextBox Field() => new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10), Margin = new Padding(0, 7, 0, 7), TextAlign = HorizontalAlignment.Left };
    private static void Add(TableLayoutPanel p, string label, TextBox field, int row) { var l = new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = Color.FromArgb(60, 74, 91) }; p.Controls.Add(l, 0, row); p.Controls.Add(field, 1, row); }
    private void Save()
    {
        if (string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(username.Text) || string.IsNullOrWhiteSpace(server.Text) || string.IsNullOrWhiteSpace(token.Text)) { MessageBox.Show(this, "نام دیتابیس، نام کاربری، آدرس سرور و توکن را وارد کنید.", "اطلاعات ناقص", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        if (!Uri.TryCreate(server.Text.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) { MessageBox.Show(this, "آدرس سرور باید با https:// شروع شود.", "آدرس نامعتبر", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        Result = new Database { Name = name.Text.Trim(), Host = host.Text.Trim(), Username = username.Text.Trim(), Password = password.Text, ServerUrl = server.Text.Trim().TrimEnd('/'), Token = token.Text.Trim() }; DialogResult = DialogResult.OK; Close();
    }
}
