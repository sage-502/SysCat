using System;
using System.Drawing;
using System.Windows.Forms;

namespace SysCat
{
    /// <summary>설정 창. 필요할 때만 생성되고 닫으면 해제된다.</summary>
    internal sealed class SettingsForm : Form
    {
        readonly Action<Settings> apply;
        readonly Settings s;
        readonly TableLayoutPanel table;
        readonly ToolTip help = new ToolTip();

        TextBox name;
        NumericUpDown size, speed, walkThr, runThr, cpuThr, memThr, tempThr, batThr, idleMin, sleepCpu, sample;
        CheckBox outline, enCpu, enMem, enTemp, enCharge, enLowBat, enSleep, autostart, hideFs;
        Button bBase, bCpu, bMem, bTemp, bCharge, bLowBat;
        Label prioState;
        string[] motionOrder, colorOrder;

        public SettingsForm(Settings settings, int tempStatus, Action<Settings> onApply)
        {
            s = settings;
            apply = onApply;

            Text = Edition.Title + " 설정";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            ShowInTaskbar = true;
            TopMost = true;

            table = new TableLayoutPanel();
            table.ColumnCount = 2;
            table.AutoSize = true;
            table.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            table.Padding = new Padding(12, 8, 12, 8);
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            // ---- 일반
            Header("일반");
            name = new TextBox(); name.Width = 160; name.MaxLength = 20;
            Row("고양이 이름", name);
            size = Num(24, 192); Row("크기", Flow(size, Lbl("px (기본 48)")));
            speed = Num(25, 300); speed.Increment = 25; Row("애니메이션 속도", Flow(speed, Lbl("%")));
            outline = new CheckBox(); outline.Text = "배경과 구분되는 얇은 외곽선"; outline.AutoSize = true;
            Row("", outline);

            // ---- 색상
            Header("색상");
            bBase = ColorBtn(); bCpu = ColorBtn(); bMem = ColorBtn();
            bTemp = ColorBtn(); bCharge = ColorBtn(); bLowBat = ColorBtn();
            Row("기본 / CPU 높음", Flow(bBase, Lbl("   "), bCpu));
            Row("메모리 높음 / 고온", Flow(bMem, Lbl("   "), bTemp));
            Row("충전 중 / 배터리 부족", Flow(bCharge, Lbl("   "), bLowBat));

            // ---- 반응 및 기준
            Header("상태별 반응과 판단 기준");
            enCpu = Chk(); walkThr = Num(1, 90); runThr = Num(6, 100); cpuThr = Num(20, 100);
            Row("CPU 사용량", Flow(enCpu, Lbl("평균"), walkThr, Lbl("% 이상 걷기,"), runThr, Lbl("% 이상 뛰기")));
            Row("", Flow(Lbl("구간 안에서는 사용량에 비례해 빨라짐.  색상 변화:"), cpuThr, Lbl("% 이상")));
            enMem = Chk(); memThr = Num(20, 100);
            Row("메모리 높음", Flow(enMem, memThr, Lbl("% 이상 → 늘어짐")));
            enTemp = Chk(); tempThr = Num(40, 110);
            Row("고온", Flow(enTemp, tempThr, Lbl("°C 이상 → 빨간색")));
            if (tempStatus == TemperatureReader.Unavailable)
            {
                Label tl = Lbl("이 PC에서는 온도를 읽을 수 없어 고온 반응이 동작하지 않습니다.");
                tl.ForeColor = Color.DimGray;
                Row("", tl);
            }
            enCharge = Chk();
            Row("충전", Flow(enCharge, Lbl("충전 시작 시 기뻐함")));
            enLowBat = Chk(); batThr = Num(5, 60);
            Row("배터리 부족", Flow(enLowBat, batThr, Lbl("% 이하 → 웅크림")));
            enSleep = Chk(); idleMin = Num(1, 240); sleepCpu = Num(1, 100);
            Row("잠자기", Flow(enSleep, Lbl("입력 없음"), idleMin, Lbl("분 이상, CPU"), sleepCpu, Lbl("% 미만")));
            sample = Num(3, 10);
            Row("수집 간격", Flow(sample, Lbl("초")));

            // 우선순위는 창이 너무 길어지지 않도록 별도의 작은 창에서 바꾼다.
            Button bPrio = new Button(); bPrio.Text = "바꾸기..."; bPrio.AutoSize = true;
            bPrio.Click += delegate { OpenPriority(); };
            prioState = Lbl("");
            Row("겹칠 때 우선순위", Flow(bPrio, prioState));

            // ---- 시스템
            Header("시스템");
            autostart = new CheckBox(); autostart.Text = "Windows 시작 시 자동 실행"; autostart.AutoSize = true;
            Row("", autostart);
            hideFs = new CheckBox(); hideFs.Text = "전체 화면 프로그램 사용 중 숨기기"; hideFs.AutoSize = true;
            Row("", hideFs);

            Label path = Lbl("설정 파일: " + Settings.FilePath);
            path.ForeColor = Color.DimGray;
            Row("", path);

            // ---- 버튼
            Button bDef = new Button(); bDef.Text = "기본값"; bDef.AutoSize = true;
            Button bOk = new Button(); bOk.Text = "확인"; bOk.AutoSize = true;
            Button bCancel = new Button(); bCancel.Text = "취소"; bCancel.AutoSize = true;
            bDef.Click += delegate { Fill(new Settings()); };
            bOk.Click += delegate { OnOk(); };
            bCancel.Click += delegate { Close(); };
            AcceptButton = bOk; CancelButton = bCancel;
            FlowLayoutPanel buttons = Flow(bDef, Lbl("          "), bOk, bCancel);
            buttons.Anchor = AnchorStyles.Right;
            buttons.Margin = new Padding(0, 10, 0, 0);
            table.Controls.Add(buttons, 0, table.RowCount);
            table.SetColumnSpan(buttons, 2);
            table.RowCount++;

            Controls.Add(table);
            Fill(s);
            autostart.Checked = Autostart.IsEnabled();
        }

        // ------------------------------------------------------------------ 레이아웃 도우미

        void Header(string text)
        {
            Label l = new Label();
            l.Text = text; l.AutoSize = true;
            l.Font = new Font(Font, FontStyle.Bold);
            l.Margin = new Padding(0, table.RowCount == 0 ? 4 : 12, 0, 4);
            table.Controls.Add(l, 0, table.RowCount);
            table.SetColumnSpan(l, 2);
            table.RowCount++;
        }

        void Row(string label, Control c)
        {
            Label l = Lbl(label);
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(0, 3, 12, 3);
            table.Controls.Add(l, 0, table.RowCount);
            c.Anchor = AnchorStyles.Left;
            table.Controls.Add(c, 1, table.RowCount);
            table.RowCount++;
        }

        static Label Lbl(string t)
        {
            Label l = new Label();
            l.Text = t; l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(2, 6, 2, 3);
            return l;
        }

        static FlowLayoutPanel Flow(params Control[] cs)
        {
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true; f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            f.WrapContents = false; f.Margin = new Padding(0);
            f.Controls.AddRange(cs);
            return f;
        }

        static NumericUpDown Num(int min, int max)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min; n.Maximum = max; n.Width = 56;
            return n;
        }

        CheckBox Chk()
        {
            CheckBox c = new CheckBox();
            c.Text = "사용"; c.AutoSize = true;
            c.Margin = new Padding(2, 4, 6, 2);
            return c;
        }

        Button ColorBtn()
        {
            Button b = new Button();
            b.Width = 64; b.Height = 22;
            b.FlatStyle = FlatStyle.Flat;
            b.Click += delegate
            {
                using (ColorDialog d = new ColorDialog())
                {
                    d.Color = b.BackColor; d.FullOpen = true;
                    if (d.ShowDialog(this) == DialogResult.OK) b.BackColor = d.Color;
                }
            };
            return b;
        }

        // ------------------------------------------------------------------ 값 채우기 / 적용

        void Fill(Settings v)
        {
            name.Text = v.Name;
            size.Value = v.Size; speed.Value = v.AnimSpeed; outline.Checked = v.Outline;
            bBase.BackColor = v.BaseColor; bCpu.BackColor = v.CpuColor; bMem.BackColor = v.MemColor;
            bTemp.BackColor = v.TempColor; bCharge.BackColor = v.ChargeColor; bLowBat.BackColor = v.LowBatColor;
            enCpu.Checked = v.EnableCpu; walkThr.Value = v.WalkStart; runThr.Value = v.RunStart; cpuThr.Value = v.CpuHigh;
            enMem.Checked = v.EnableMem; memThr.Value = v.MemHigh;
            enTemp.Checked = v.EnableTemp; tempThr.Value = v.TempHigh;
            enCharge.Checked = v.EnableCharge;
            enLowBat.Checked = v.EnableLowBat; batThr.Value = v.LowBat;
            enSleep.Checked = v.EnableSleep; idleMin.Value = v.SleepIdleMin; sleepCpu.Value = v.SleepCpuMax;
            sample.Value = v.SampleSec;
            motionOrder = v.MotionOrder; colorOrder = v.ColorOrder; ShowPriority();
            hideFs.Checked = v.HideFullscreen;
        }

        void OnOk()
        {
            s.Name = name.Text;
            s.Size = (int)size.Value; s.AnimSpeed = (int)speed.Value; s.Outline = outline.Checked;
            s.BaseColor = bBase.BackColor; s.CpuColor = bCpu.BackColor; s.MemColor = bMem.BackColor;
            s.TempColor = bTemp.BackColor; s.ChargeColor = bCharge.BackColor; s.LowBatColor = bLowBat.BackColor;
            s.EnableCpu = enCpu.Checked; s.CpuHigh = (int)cpuThr.Value;
            s.WalkStart = (int)walkThr.Value; s.RunStart = (int)runThr.Value;
            if (s.RunStart <= s.WalkStart)
            {
                MessageBox.Show(this, "뛰기 기준은 걷기 기준보다 커야 합니다. 걷기 기준 + 5%로 맞춥니다.", Edition.Title,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            s.EnableMem = enMem.Checked; s.MemHigh = (int)memThr.Value;
            s.EnableTemp = enTemp.Checked; s.TempHigh = (int)tempThr.Value;
            s.EnableCharge = enCharge.Checked;
            s.EnableLowBat = enLowBat.Checked; s.LowBat = (int)batThr.Value;
            s.EnableSleep = enSleep.Checked; s.SleepIdleMin = (int)idleMin.Value; s.SleepCpuMax = (int)sleepCpu.Value;
            s.SampleSec = (int)sample.Value;
            s.MotionOrder = motionOrder; s.ColorOrder = colorOrder;
            s.HideFullscreen = hideFs.Checked;
            s.Clamp();

            try
            {
                if (autostart.Checked != Autostart.IsEnabled()) Autostart.Set(autostart.Checked);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                MessageBox.Show(this, "자동 실행 설정을 바꾸지 못했습니다: " + ex.Message, Edition.Title,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            apply(s);
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) help.Dispose();
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------ 우선순위

        static readonly string[] MotionIds = Settings.DefaultMotionOrder;
        static readonly string[] MotionNames = { "배터리 부족 → 웅크림", "뛰기 (CPU 사용량 큼)", "메모리 높음 → 늘어짐", "자리 비움 → 잠", "걷기 (CPU 사용량 보통)" };
        static readonly string[] ColorIds = Settings.DefaultColorOrder;
        static readonly string[] ColorNames = { "고온", "배터리 부족", "CPU 높음", "메모리 높음", "충전 중" };

        void ShowPriority()
        {
            bool def = string.Join(",", motionOrder) == string.Join(",", Settings.DefaultMotionOrder)
                    && string.Join(",", colorOrder) == string.Join(",", Settings.DefaultColorOrder);
            prioState.Text = def ? "기본 순서" : "사용자 지정";
        }

        void OpenPriority()
        {
            using (PriorityDialog d = new PriorityDialog(Font, motionOrder, colorOrder))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                motionOrder = d.MotionList.Ids; colorOrder = d.ColorList.Ids;
                ShowPriority();
            }
        }

        /// <summary>자세·색상 우선순위를 나란히 바꾸는 작은 창. 확인을 눌러도 설정 창의 확인 전까지는 적용되지 않는다.</summary>
        sealed class PriorityDialog : Form
        {
            public readonly OrderList MotionList, ColorList;

            public PriorityDialog(Font font, string[] motion, string[] color)
            {
                Text = Edition.Title + " 우선순위";
                Font = font;
                AutoScaleMode = AutoScaleMode.Dpi;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false; MinimizeBox = false;
                StartPosition = FormStartPosition.CenterParent;
                AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
                ShowInTaskbar = false;
                TopMost = true;

                MotionList = new OrderList(MotionIds, MotionNames, Settings.FixMotionOrder);
                ColorList = new OrderList(ColorIds, ColorNames, null);
                MotionList.Ids = motion; ColorList.Ids = color;

                TableLayoutPanel t = new TableLayoutPanel();
                t.ColumnCount = 2; t.AutoSize = true; t.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                t.Padding = new Padding(12, 10, 12, 10);
                Label hm = Lbl("자세 (위가 먼저)"), hc = Lbl("색상 (위가 먼저)");
                hm.Font = hc.Font = new Font(font, FontStyle.Bold);
                t.Controls.Add(hm, 0, 0); t.Controls.Add(hc, 1, 0);
                MotionList.Panel.Margin = new Padding(0, 0, 20, 0);
                t.Controls.Add(MotionList.Panel, 0, 1); t.Controls.Add(ColorList.Panel, 1, 1);

                Label hint = Lbl("항목을 고른 뒤 ▲▼로 옮기세요. 처음 해당하는 상태 하나가 보입니다.\n뛰기는 걷기보다 아래로 내릴 수 없습니다 (뛰는 동안에도 걷기 조건이 켜져 있음).");
                hint.ForeColor = Color.DimGray; hint.Margin = new Padding(2, 10, 2, 0);
                t.Controls.Add(hint, 0, 2); t.SetColumnSpan(hint, 2);

                Button bDef = new Button(); bDef.Text = "기본 순서"; bDef.AutoSize = true;
                Button bOk = new Button(); bOk.Text = "확인"; bOk.AutoSize = true; bOk.DialogResult = DialogResult.OK;
                Button bCancel = new Button(); bCancel.Text = "취소"; bCancel.AutoSize = true; bCancel.DialogResult = DialogResult.Cancel;
                bDef.Click += delegate { MotionList.Ids = Settings.DefaultMotionOrder; ColorList.Ids = Settings.DefaultColorOrder; };
                AcceptButton = bOk; CancelButton = bCancel;
                FlowLayoutPanel buttons = Flow(bDef, Lbl("          "), bOk, bCancel);
                buttons.Anchor = AnchorStyles.Right; buttons.Margin = new Padding(0, 12, 0, 0);
                t.Controls.Add(buttons, 0, 3); t.SetColumnSpan(buttons, 2);
                Controls.Add(t);
            }

            protected override void OnLoad(EventArgs e)
            {
                base.OnLoad(e);
                MotionList.Fit(); ColorList.Fit();   // 글꼴과 화면 배율이 정해진 뒤 모든 항목이 보이게 크기를 맞춘다
            }
        }

        /// <summary>순서를 바꿀 수 있는 목록 (목록 + ▲▼ 버튼). 값은 항목 id 배열.</summary>
        sealed class OrderList
        {
            public readonly FlowLayoutPanel Panel;
            readonly ListBox box = new ListBox();
            readonly string[] allIds, names;
            readonly Func<string[], string[]> fix;   // 허용되지 않는 순서를 바로잡는 규칙 (없으면 null)
            string[] ids;

            public OrderList(string[] allIds, string[] names, Func<string[], string[]> fix)
            {
                this.allIds = allIds; this.names = names; this.fix = fix;
                ids = allIds;
                box.IntegralHeight = false;
                Button up = Arrow("▲", -1), down = Arrow("▼", +1);
                FlowLayoutPanel arrows = Flow(up, down);
                arrows.FlowDirection = FlowDirection.TopDown;
                Panel = Flow(box, arrows);
                Show(0);
            }

            public string[] Ids
            {
                get { return (string[])ids.Clone(); }
                set { ids = (string[])value.Clone(); Show(0); }
            }

            public void Fit()
            {
                int w = 0;
                foreach (object o in box.Items) w = Math.Max(w, TextRenderer.MeasureText(o.ToString(), box.Font).Width);
                int border = box.Height - box.ClientSize.Height;
                box.Height = box.ItemHeight * allIds.Length + border;
                box.Width = w + border + box.ItemHeight;   // 여유: 테두리 + 한 글자쯤
            }

            Button Arrow(string text, int dir)
            {
                Button b = new Button();
                b.Text = text; b.AutoSize = true; b.MinimumSize = new Size(30, 0);
                b.Margin = new Padding(4, 0, 0, 2);
                b.Click += delegate { Move(dir); };
                return b;
            }

            void Move(int dir)
            {
                int i = box.SelectedIndex, j = i + dir;
                if (i < 0 || j < 0 || j >= ids.Length) return;
                string[] next = (string[])ids.Clone();
                string t = next[i]; next[i] = next[j]; next[j] = t;
                if (fix != null && string.Join(",", fix(next)) != string.Join(",", next)) { System.Media.SystemSounds.Beep.Play(); return; }
                ids = next;
                Show(j);
            }

            void Show(int select)
            {
                box.BeginUpdate();
                box.Items.Clear();
                for (int i = 0; i < ids.Length; i++)
                    box.Items.Add((i + 1) + ". " + names[Array.IndexOf(allIds, ids[i])]);
                box.EndUpdate();
                box.SelectedIndex = select;
            }
        }
    }
}