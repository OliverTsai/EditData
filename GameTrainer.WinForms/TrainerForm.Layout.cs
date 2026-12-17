namespace GameTrainer.WinForms;

internal sealed partial class TrainerForm
{
    private static readonly Color Ink = Color.FromArgb(27, 48, 64);
    private static readonly Color Muted = Color.FromArgb(70, 89, 104);
    private static readonly Color Surface = Color.White;
    private static readonly Color Canvas = Color.FromArgb(238, 243, 246);
    private static readonly Color Accent = Color.FromArgb(0, 92, 88);

    private readonly ListBox targets = new()
    {
        AccessibleName = "本機目標清單",
        Dock = DockStyle.Fill,
        HorizontalScrollbar = true,
        IntegralHeight = false,
    };
    private readonly ListView candidates = new()
    {
        AccessibleName = "候選清單",
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
        HideSelection = false,
    };
    private readonly TextBox searchValue = Input("搜尋值", "100");
    private readonly TextBox newValue = Input("修改值");
    private readonly TextBox freezeValue = Input("鎖定值");
    private readonly TextBox count = Display("候選筆數", 112);
    private readonly TextBox selectedTarget = Display("目前選取", 200);
    private readonly TextBox confirmed = Display("已確認金幣", 220);
    private readonly TextBox preview = Display("修改預覽", 300);
    private readonly TextBox readback = Display("回讀結果", 176);
    private readonly TextBox lockState = Display("鎖定狀態", 176);
    private readonly TextBox status = Display("操作狀態", 650);

    private readonly Button refresh = ButtonOf("重新整理", 98);
    private readonly Button firstScan = ButtonOf("初次搜尋", 98, primary: true);
    private readonly Button nextScan = ButtonOf("再次搜尋", 98);
    private readonly Button clear = ButtonOf("清除搜尋", 94);
    private readonly Button locate = ButtonOf("重新定位金幣", 122);
    private readonly Button prepare = ButtonOf("預覽修改", 98);
    private readonly Button confirm = ButtonOf("確認修改", 98, primary: true);
    private readonly Button cancel = ButtonOf("取消修改", 94);
    private readonly Button freeze = ButtonOf("鎖定金幣", 98);
    private readonly Button stop = ButtonOf("停止鎖定", 94);

    private void BuildLayout()
    {
        SuspendLayout();
        Text = "GameTrainer — 本機 TestGame";
        Font = new Font("Segoe UI", 10F);
        ForeColor = Ink;
        BackColor = Canvas;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1000, 640);
        ClientSize = new Size(1100, 690);

        var frame = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18, 12, 18, 12),
            ColumnCount = 1,
            RowCount = 3,
        };
        frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 68));
        frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 57));
        Controls.Add(frame);

        var heading = new Label
        {
            Text = "GameTrainer",
            Font = new Font(Font.FontFamily, 23F, FontStyle.Bold),
            ForeColor = Ink,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        frame.Controls.Add(heading, 0, 0);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 247));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        frame.Controls.Add(body, 0, 1);
        body.Controls.Add(BuildTargetPanel(), 0, 0);
        body.Controls.Add(BuildWorkspace(), 1, 0);

        status.BackColor = Canvas;
        status.Multiline = true;
        status.WordWrap = true;
        status.Dock = DockStyle.Fill;
        status.Margin = new Padding(3, 13, 3, 0);
        status.Text = "啟動本機 TestGame 後，按「重新整理」。";
        frame.Controls.Add(status, 0, 2);
        ResumeLayout();
    }

    private TableLayoutPanel BuildTargetPanel()
    {
        var panel = SurfacePanel(4);
        panel.Margin = new Padding(0, 0, 12, 0);
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
        panel.Controls.Add(Title("本機 TestGame"), 0, 0);
        panel.Controls.Add(refresh, 0, 1);
        panel.Controls.Add(targets, 0, 2);
        selectedTarget.Dock = DockStyle.Fill;
        selectedTarget.Margin = new Padding(2, 9, 2, 0);
        panel.Controls.Add(selectedTarget, 0, 3);
        return panel;
    }

    private TableLayoutPanel BuildWorkspace()
    {
        var panel = SurfacePanel(7);
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

        panel.Controls.Add(Title("搜尋與修改"), 0, 0);
        panel.Controls.Add(Row(Caption("搜尋值"), searchValue, firstScan, nextScan, clear, locate), 0, 1);
        panel.Controls.Add(Row(count, confirmed), 0, 2);
        candidates.Columns.Add("欄位識別碼", 160);
        candidates.Columns.Add("欄位名稱", 200);
        candidates.Columns.Add("目前值", 125, HorizontalAlignment.Right);
        panel.Controls.Add(candidates, 0, 3);
        panel.Controls.Add(Row(Caption("修改值"), newValue, prepare, confirm, cancel), 0, 4);
        panel.Controls.Add(Row(preview, readback), 0, 5);
        panel.Controls.Add(Row(Caption("鎖定值"), freezeValue, freeze, stop, lockState), 0, 6);
        return panel;
    }

    private static TableLayoutPanel SurfacePanel(int rows) => new()
    {
        Dock = DockStyle.Fill,
        Padding = new Padding(14, 12, 14, 9),
        Margin = Padding.Empty,
        ColumnCount = 1,
        RowCount = rows,
        BackColor = Surface,
    };

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false };
        row.Controls.AddRange(controls);
        return row;
    }

    private Label Title(string text) => new()
    {
        Text = text,
        Font = new Font(Font.FontFamily, 14F, FontStyle.Bold),
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = Ink,
    };

    private static Label Caption(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Margin = new Padding(2, 10, 8, 0),
        ForeColor = Muted,
    };

    private static TextBox Input(string accessibleName, string value = "") => new()
    {
        AccessibleName = accessibleName,
        Text = value,
        Width = 103,
        Margin = new Padding(0, 6, 7, 0),
    };

    private static TextBox Display(string accessibleName, int width) => new()
    {
        AccessibleName = accessibleName,
        Width = width,
        ReadOnly = true,
        BorderStyle = BorderStyle.None,
        TabStop = false,
        BackColor = Surface,
        ForeColor = Muted,
        Margin = new Padding(2, 6, 6, 0),
    };

    private static Button ButtonOf(string text, int width, bool primary = false)
    {
        var button = new Button
        {
            Text = text,
            Width = width,
            Height = 35,
            Margin = new Padding(0, 1, 6, 0),
        };
        if (primary)
        {
            button.BackColor = Accent;
            button.ForeColor = Color.White;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
        }
        return button;
    }
}
