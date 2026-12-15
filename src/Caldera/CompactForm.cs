namespace Caldera;

/// <summary>Small always-on-top monitor fed by the main window's polling loop.</summary>
public sealed class CompactForm : Form
{
    readonly StatusHeader _status = new() { Margin = new Padding(0, 0, 0, 12) };
    readonly MetricTile _gpu = new("GPU"), _vram = new("VRAM"), _ram = new("System RAM"), _gen = new("Generation");

    public CompactForm(AppStore store)
    {
        Text = "Caldera Monitor";
        Ui.Prepare(this);
        FormBorderStyle = FormBorderStyle.Sizable; // tool windows get an undersized close button
        MinimizeBox = MaximizeBox = false;
        TopMost = true;
        ShowInTaskbar = false;
        ClientSize = new Size(400, 310);
        MinimumSize = new Size(360, 330);
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(12, 12, 12, 0), BackColor = Theme.Window };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        t.Controls.Add(_status, 0, 0);
        t.SetColumnSpan(_status, 2);
        MetricTile[] tiles = [_gpu, _vram, _ram, _gen];
        for (int i = 0; i < 4; i++)
        {
            tiles[i].Dock = DockStyle.Fill;
            tiles[i].Margin = new Padding(0, 0, i % 2 == 0 ? 12 : 0, 12);
            t.Controls.Add(tiles[i], i % 2, 1 + i / 2);
        }
        Controls.Add(t);
        ResumeLayout();

        StartPosition = FormStartPosition.Manual; // placed after scaling, when the width is final
        var p = store.Settings.CompactPosition;
        var area = Screen.PrimaryScreen!.WorkingArea;
        Location = p is { Length: 2 } && Screen.AllScreens.Any(s => s.WorkingArea.Contains(p[0] + 40, p[1] + 10))
            ? new Point(p[0], p[1]) : new Point(area.Right - Width - 24, area.Top + 24);
        FormClosing += (_, _) => { store.Settings.CompactPosition = [Location.X, Location.Y]; store.SaveSettings(); };
    }

    public void CopyStatus(StatusHeader status) => _status.CopyFrom(status);

    /// <summary>Copies what the main window's tiles show, so both views always agree.</summary>
    public void CopyTiles(MetricTile gpu, MetricTile vram, MetricTile ram, MetricTile gen)
    {
        _gpu.CopyFrom(gpu);
        _vram.CopyFrom(vram);
        _ram.CopyFrom(ram);
        _gen.CopyFrom(gen);
    }
}
