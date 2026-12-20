using WinMigrate.Core;

namespace WinMigrate.App;

public sealed class MainForm : Form
{
    private static readonly Color Bg = Color.FromArgb(246, 247, 250);
    private static readonly Color Accent = Color.FromArgb(37, 99, 235);
    private static readonly Color Dark = Color.FromArgb(17, 24, 39);
    private static readonly Color Muted = Color.FromArgb(107, 114, 128);

    private readonly TextBox _code = new() { Text = new Random().Next(100000, 999999).ToString(), Font = new Font("Segoe UI", 20, FontStyle.Bold), TextAlign = HorizontalAlignment.Center, Width = 180 };
    private readonly TextBox _host = new() { PlaceholderText = "对方 IP（留空自动发现）", Width = 240 };
    private readonly RadioButton _send = new() { Text = "我是旧机（发送方）", Checked = true, AutoSize = true, Font = new Font("Microsoft YaHei UI", 11) };
    private readonly RadioButton _receive = new() { Text = "我是新机（接收方）", AutoSize = true, Font = new Font("Microsoft YaHei UI", 11) };
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, BackgroundColor = Color.White, BorderStyle = BorderStyle.None, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect };
    private readonly TextBox _log = new() { Dock = DockStyle.Bottom, Height = 110, Multiline = true, ReadOnly = true, BackColor = Color.FromArgb(17, 24, 39), ForeColor = Color.FromArgb(209, 250, 229), Font = new Font("Consolas", 9), BorderStyle = BorderStyle.None };
    private readonly Button _start = new() { Text = "开始配对迁移", Width = 180, Height = 44, BackColor = Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 12, FontStyle.Bold) };

    public MainForm()
    {
        Text = "WinMigrate 换机迁移";
        Size = new Size(980, 680);
        BackColor = Bg;
        Font = new Font("Microsoft YaHei UI", 10);
        _start.FlatAppearance.BorderSize = 0;

        var header = new Panel { Dock = DockStyle.Top, Height = 86, BackColor = Dark };
        header.Controls.Add(new Label { Text = "WinMigrate 换机迁移", ForeColor = Color.White, Font = new Font("Microsoft YaHei UI", 20, FontStyle.Bold), Location = new Point(24, 14), AutoSize = true });
        header.Controls.Add(new Label { Text = "先装软件 → 迁软件数据 → 传文档 · 局域网加密直连 · 旧机只读", ForeColor = Color.FromArgb(156, 163, 175), Location = new Point(26, 52), AutoSize = true });

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 118, Padding = new Padding(20, 14, 20, 8), BackColor = Color.White };
        top.Controls.AddRange([_send, _receive,
            new Label { Text = "配对码", AutoSize = true, ForeColor = Muted, Margin = new Padding(24, 10, 6, 0) }, _code,
            new Label { Text = "对方地址", AutoSize = true, ForeColor = Muted, Margin = new Padding(24, 10, 6, 0) }, _host, _start]);

        _grid.Columns.AddRange(
            new DataGridViewCheckBoxColumn { HeaderText = "装", Width = 44 },
            new DataGridViewTextBoxColumn { HeaderText = "软件" },
            new DataGridViewTextBoxColumn { HeaderText = "旧机版本", Width = 110 },
            new DataGridViewTextBoxColumn { HeaderText = "状态", Width = 120 },
            new DataGridViewTextBoxColumn { HeaderText = "重要性", Width = 90 },
            new DataGridViewTextBoxColumn { HeaderText = "理由" });

        Controls.Add(_grid);
        Controls.Add(_log);
        Controls.Add(top);
        Controls.Add(header);
        _start.Click += async (_, _) => await RunAsync();
        Log("两台电脑同局域网打开本程序，一台选旧机一台选新机，配对码填一致。");
        Log("浏览器密码 DPAPI 绑旧机迁不过去，请开浏览器同步；微信等聊天迁前请关闭软件。");
    }

    private void Log(string s) => BeginInvoke(() => _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {s}\r\n"));

    private async Task RunAsync()
    {
        _start.Enabled = false;
        try
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (_receive.Checked)
            {
                Log("接收方等待配对，配对码 " + _code.Text);
                using var peer = await Peer.ListenOnceAsync(Discovery.TcpPort, _code.Text.Trim(), Environment.MachineName);
                Log("已配对：" + peer.RemoteName + "，等待清单…");
                var report = await Transfer.ReceiveAsync(peer, profile, WindowsScan.GetDrives(),
                    approve: m => ReceiverFlow.ApproveAsync(m, profile, WindowsScan.GetDrives(), installApps: true, Log, compared =>
                        BeginInvoke(() =>
                        {
                            _grid.Rows.Clear();
                            foreach (var c in compared)
                                _grid.Rows.Add(c.Status == CompareStatus.Missing && c.Level != Importance.Ignorable,
                                    c.Old.Name, c.Old.Version ?? "", c.Status.ToString(), c.Level.ToString(), c.Reason);
                        })),
                    log: Log);
                Log($"完成：成功{report.Ok} 跳过{report.Skipped} 失败{report.Failed.Count}");
                foreach (var f in report.Failed) Log("失败 " + f);
                foreach (var m in report.Mappings) Log("路径映射 " + m);
            }
            else
            {
                var apps = WindowsScan.ScanInstalledApps();
                var files = Scanner.ScanAppData(profile).Concat(Scanner.ScanDocuments(profile)).ToList();
                Log($"扫描完成：软件{apps.Count} 个，文件{files.Count} 个");
                var host = _host.Text.Trim();
                if (string.IsNullOrEmpty(host))
                {
                    Log("自动发现接收方…");
                    var found = await Discovery.ListenAsync(TimeSpan.FromSeconds(30));
                    if (found == null) { Log("没发现接收方，请手动填对方 IP"); return; }
                    host = found.Value.Host;
                    Log($"发现 {found.Value.Name} @ {host}");
                }
                using var peer = await Peer.ConnectAsync(host, Discovery.TcpPort, _code.Text.Trim(), Environment.MachineName);
                Log("已配对：" + peer.RemoteName);
                var report = await Transfer.SendAsync(peer, Transfer.BuildManifest(profile, apps, files), Log);
                Log($"完成：成功{report.Ok} 跳过{report.Skipped} 失败{report.Failed.Count}");
                foreach (var f in report.Failed) Log("失败 " + f);
            }
        }
        catch (Exception ex) { Log("出错：" + ex.Message); }
        finally { _start.Enabled = true; }
    }
}
