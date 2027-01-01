// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 耳机设置。打开窗口仅读取状态；麦克风、侧音、EQ 分别由独立按钮提交。
using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public sealed class HeadsetAudioForm : Form
    {
        private readonly MouseBatteryInfo device;
        private readonly Label notice;
        private readonly CurveEditor playback, recording;
        private readonly ComboBox speakers, microphones;
        private readonly CheckBox highPass, enabled, automatic, mute, restore;
        private readonly NumericUpDown level;
        private readonly ProgressBar meter;
        private readonly TextBox rules;
        private readonly System.Windows.Forms.Timer peakTimer = new System.Windows.Forms.Timer();
        private HeadsetEndpoint.Microphone microphone;
        private readonly Button setMic;
        private readonly TabControl tabs = new TabControl();
        private static readonly Color Ink = Color.FromArgb(31, 44, 67);
        private static readonly Color Teal = Color.FromArgb(0, 109, 100);
        private static readonly Color Paper = Color.FromArgb(245, 248, 251);

        private static T Put<T>(Control host, T item, int x, int y, int w, int h) where T : Control
        {
            item.SetBounds(x,y,w,h);
            host.Controls.Add(item);
            return item;
        }
        private static Label Caption(Control host, string text, int x, int y, int w, int h)
        {
            return Put(host, new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true }, x,y,w,h);
        }
        private static Button Command(Control host, string text, int x, int y, int w, bool primary)
        {
            Button b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                ForeColor = primary ? Color.White : Ink, BackColor = primary ? Teal : Color.FromArgb(225,234,241) };
            b.FlatAppearance.BorderSize = 0;
            return Put(host, b, x,y,w,34);
        }
        private static CheckBox Check(Control host, string text, bool value, int x, int y, int w)
        {
            return Put(host, new CheckBox { Text = text, Checked = value }, x,y,w,30);
        }
        private static NumericUpDown Number(Control host, int min, int max, int x, int y)
        {
            return Put(host, new NumericUpDown { Minimum = min, Maximum = max }, x,y,85,30);
        }
        private TabPage Page(string title)
        {
            TabPage p = new TabPage(title) { BackColor = Paper, ForeColor = Ink, AutoScroll = true };
            tabs.TabPages.Add(p);
            return p;
        }
        private ComboBox Endpoint(Control page, bool capture, Guid selected)
        {
            Caption(page, capture ? "录音端点" : "播放端点", 16,12,94,30);
            ComboBox box = Put(page, new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList },110,13,595,30);
            box.Items.Add("不处理此端点");
            box.SelectedIndex = 0;
            try
            {
                int matches = 0;
                HeadsetEndpoint paired = null;
                foreach (HeadsetEndpoint endpoint in HeadsetEndpoint.List(capture))
                {
                    box.Items.Add(endpoint);
                    if (endpoint.Id == selected) box.SelectedItem = endpoint;
                    if (HeadsetEndpoint.SameReceiver(device.HardwareId,endpoint.DevicePath)) { matches++; paired = endpoint; }
                }
                if (matches == 1 && selected == Guid.Empty && !HeadsetAudio.HasProfile) box.SelectedItem = paired;
                if (selected != Guid.Empty && box.SelectedIndex == 0)
                    notice.Text = "原端点已断开。保存前请检查播放和录音设备。";
            }
            catch (Exception ex) { notice.Text = ex.Message; }
            return box;
        }

        public HeadsetAudioForm(MouseBatteryInfo target)
        {
            device = target;
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9.5f);
            BackColor = Color.White;
            ForeColor = Ink;
            Text = "FerrisPulse  ·  耳机音效";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            AutoScroll = true;
            ClientSize = new Size(784,636);
            var heading = Caption(this, target.DisplayName + "   /   音频设置", 22,9,545,36);
            heading.Font = new Font(Font.FontFamily, 13f, FontStyle.Bold);
            notice = Caption(this, "选择目标设备后保存。音效需要 Equalizer APO，侧音和麦克风音量可独立使用。",22,574,735,48);
            notice.ForeColor = Teal;
            HeadsetProfile profile;
            try { profile = HeadsetAudio.Load(); }
            catch (Exception ex) { profile = new HeadsetProfile(); notice.Text = "读取失败：" + ex.Message; }
            enabled = Check(this, "启用 EQ", profile.Enabled, 632,12,125);
            Put(this, tabs,20,55,744,462);
            TabPage output = Page("  耳机 EQ  ");
            TabPage input = Page("  麦克风 EQ  ");
            TabPage controls = Page("  麦克风与侧音  ");
            TabPage games = Page("  应用预设  ");
            TabPage setup = Page("  配置说明  ");
            speakers = Endpoint(output,false,profile.Output);
            microphones = Endpoint(input,true,profile.Input);
            playback = new CurveEditor(output,profile.Playback);
            recording = new CurveEditor(input,profile.Recording);
            highPass = Check(input, "80 Hz 高通", profile.HighPass,550,386,155);
            Caption(controls,"麦克风控制   /   使用「麦克风 EQ」页选中的录音端点",20,16,684,32).ForeColor = Teal;
            Caption(controls,"输入音量 (%)",20,66,115,30);
            level = Number(controls,0,100,140,68);
            mute = Check(controls,"静音",false,260,65,110);
            setMic = Command(controls,"应用麦克风",510,62,185,true);
            setMic.Click += delegate {
                try { microphone.Apply((int)level.Value,mute.Checked); notice.Text = "已更新所选麦克风的系统音量和静音。"; }
                catch (Exception ex) { notice.Text = ex.Message; }
            };
            Caption(controls,"输入电平",20,114,115,30);
            meter = Put(controls,new ProgressBar(),140,119,555,16);
            Caption(controls,"仅显示系统提供的峰值，不录音。没有应用使用麦克风时，电平可能一直为零。",20,150,685,32);
            peakTimer.Interval = 125;
            peakTimer.Tick += delegate {
                try { if (microphone != null) meter.Value = Math.Max(0,microphone.Peak); }
                catch { ReleaseMic(); notice.Text = "麦克风已断开，请重新选择。"; }
            };
            microphones.SelectedIndexChanged += delegate { BindMic(); };
            tabs.SelectedIndexChanged += delegate { if (tabs.SelectedTab == controls && microphone != null) peakTimer.Start(); else peakTimer.Stop(); };
            BindMic();
            if (target.Capabilities != null && target.Capabilities.SupportsSidetone)
            {
                int last, auto;
                bool saved = DriverStateStore.TryLoadCustomActionValue(target.DeviceId,"sidetone",out last);
                bool remember = DriverStateStore.TryLoadCustomActionValue(target.DeviceId,"restoreSidetone",out auto) && auto == 1;
                Caption(controls,"侧音   /   将自己的声音送回耳机",20,209,680,34).ForeColor = Teal;
                Caption(controls,"仅在麦克风使用时可听到。耳机不支持回读，显示的是上次成功设置的值。",20,245,688,34);
                var choices = Put(controls,new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList },20,298,200,30);
                for (int i = 0; i <= 100; i += 10) choices.Items.Add(i == 0 ? "关闭侧音" : i + "%");
                choices.SelectedIndex = saved && last >= 0 && last <= 100 ? last / 10 : 1;
                restore = Check(controls,"启动及重连后自动恢复",remember,248,296,245);
                var apply = Command(controls,"应用侧音",510,294,185,true);
                var info = Caption(controls, saved ? "上次设置：" + last + "%" : "尚未设置。10% 为建议起点，点击应用后才会写入。",20,346,684,45);
                apply.Click += delegate {
                    int value = choices.SelectedIndex * 10;
                    bool repeat = restore.Checked;
                    apply.Enabled = choices.Enabled = restore.Enabled = false;
                    info.Text = "正在等待接收器确认…";
                    ThreadPool.QueueUserWorkItem(delegate {
                        bool ok;
                        lock (HardwareCommandBus.GetDeviceLock(device))
                        {
                            ok = HardwareCommandBus.ExecuteCustomAction(device, "sidetone", value);
                            if (ok) DriverStateStore.SaveCustomActionValue(device.DeviceId,"restoreSidetone",repeat ? 1 : 0);
                        }
                        try
                        {
                            BeginInvoke((Action)delegate {
                                if (IsDisposed) return;
                                apply.Enabled = choices.Enabled = restore.Enabled = true;
                                info.Text = ok ? "接收器已确认：" + value + "%" : "未收到完整确认。请检查耳机、串口占用及连接状态。";
                            });
                        }
                        catch (InvalidOperationException) { }
                    });
                };
            }
            else Caption(controls,"此设备未声明硬件侧音能力。",20,222,650,36);

            automatic = Check(games,"按正在运行的应用自动切换播放 EQ",profile.Automatic,20,22,670);
            Caption(games,"每行一条，靠前的规则优先。应用退出时恢复保存的耳机 EQ。可用预设：平直、音乐、电影、FPS、人声。",20,65,680,55);
            rules = Put(games,new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 4096,
                Text = profile.Rules, AcceptsReturn = true },20,128,684,182);
            Command(games,"填入示例",20,334,135,false).Click += delegate {
                rules.AppendText((rules.TextLength == 0 ? "" : Environment.NewLine) + "cs2.exe = FPS\r\nQQMusic.exe = 音乐");
            };
            Caption(games,"切换时使用整套播放预设，麦克风设置保持不变。",171,333,545,36);

            Caption(setup,"01   安装 Equalizer APO，并在设备选择器中仅勾选要处理的耳机或麦克风。按安装器提示重启。",20,16,670,61);
            Caption(setup,"02   本窗口管理一对播放与录音端点。请分别选择设备，启用 EQ 并保存。其他应用的配置不会被替换。",20,84,670,61);
            Caption(setup,"03   点击下方按钮备份并接入主配置，或手动添加一次 Include: FerrisPulse.txt 。如有其他 EQ，请检查是否叠加。",20,152,670,61);
            Put(setup,new TextBox { ReadOnly = true, Text = HeadsetAudio.ConfigDirectory },20,226,678,30);
            Caption(setup,"关闭 EQ 后再次保存可旁路本软件的处理。卸载前可移除上述引用。系统独占模式可能绕过效果。",20,270,681,57);
            Command(setup,"备份并接入 Equalizer APO",20,352,245,true).Click += delegate {
                try
                {
                    HeadsetAudio.LinkInstalled();
                    notice.Text = "配置引用已就绪。请在 EQ 页选择设备并保存。";
                }
                catch (Exception ex) { notice.Text = ex.Message; }
            };
            Caption(setup,"自动余量是保守衰减，不是限幅器。",285,348,405,46);

            Command(this,"关闭",20,531,100,false).Click += delegate { Close(); };
            Command(this,"保存 EQ 和应用规则",548,531,211,true).Click += delegate {
                try
                {
                    HeadsetProfile p = new HeadsetProfile {
                        Output = Selected(speakers), Input = Selected(microphones), Playback = playback.Read(),
                        Recording = recording.Read(), Enabled = enabled.Checked, HighPass = highPass.Checked,
                        Automatic = automatic.Checked, Rules = rules.Text
                    };
                    notice.Text = HeadsetAudio.Apply(p);
                }
                catch (Exception ex) { notice.Text = "未完成应用：" + ex.Message; }
            };
            if (!String.IsNullOrEmpty(HeadsetAudio.LastError)) notice.Text = HeadsetAudio.LastError;
        }

        private static Guid Selected(ComboBox box)
        {
            HeadsetEndpoint ep = box.SelectedItem as HeadsetEndpoint;
            return ep == null ? Guid.Empty : ep.Id;
        }
        private void ReleaseMic()
        {
            peakTimer.Stop();
            if (microphone != null) microphone.Dispose();
            microphone = null;
            setMic.Enabled = mute.Enabled = level.Enabled = false;
            meter.Value = 0;
        }
        private void BindMic()
        {
            ReleaseMic();
            HeadsetEndpoint ep = microphones.SelectedItem as HeadsetEndpoint;
            if (ep == null) return;
            try
            {
                microphone = new HeadsetEndpoint.Microphone(ep);
                level.Value = microphone.Level;
                mute.Checked = microphone.Muted;
                setMic.Enabled = mute.Enabled = level.Enabled = true;
            }
            catch (Exception ex) { ReleaseMic(); notice.Text = ex.Message; }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed && setMic != null) { ReleaseMic(); peakTimer.Dispose(); }
            base.Dispose(disposing);
        }

        // Draggable ten-band view. Numeric fields remain keyboard-accessible for fine edits.
        private sealed class BandPlot : Control
        {
            private readonly NumericUpDown[] bands;
            private int drag = -1;
            public BandPlot(NumericUpDown[] values)
            {
                bands = values;
                DoubleBuffered = true;
                Cursor = Cursors.Hand;
                BackColor = Color.FromArgb(231,239,243);
                AccessibleName = "拖动频段调整增益，双击归零";
                foreach (NumericUpDown item in bands) item.ValueChanged += delegate { Invalidate(); };
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var pts = new PointF[bands.Length];
                float dy = (Height-16f)/36;
                float zero = 8+12*dy;
                using (Pen grid = new Pen(Color.FromArgb(192,210,218)))
                using (Pen stroke = new Pen(Teal,2))
                using (Brush dot = new SolidBrush(Teal))
                {
                    g.DrawLine(grid,0,zero,Width,zero);
                    for (int i = 0; i < bands.Length; i++)
                    {
                        float x = (i+.5f)*Width/bands.Length;
                        pts[i] = new PointF(x,zero-(float)bands[i].Value*dy);
                        g.DrawLine(grid,x,5,x,Height-5);
                    }
                    g.DrawLines(stroke,pts);
                    foreach (PointF pt in pts)
                    {
                        g.FillEllipse(Brushes.White,pt.X-6,pt.Y-6,12,12);
                        g.FillEllipse(dot,pt.X-4,pt.Y-4,8,8);
                    }
                }
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                drag = Math.Max(0, Math.Min(bands.Length-1, e.X*bands.Length/Width));
                if (e.Clicks == 2) { bands[drag].Value = 0; drag = -1; return; }
                Capture = true;
                OnMouseMove(e);
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (drag >= 0 && Capture && e.Button == MouseButtons.Left)
                    bands[drag].Value = Math.Max(-24M, Math.Min(12M, Math.Round(24M - 72M*(e.Y-8)/(Height-16))/2M));
            }
            protected override void OnMouseUp(MouseEventArgs e) { Capture = false; drag = -1; }
        }

        private sealed class CurveEditor
        {
            private readonly NumericUpDown[] gains = new NumericUpDown[10];
            private readonly NumericUpDown preamp;
            private readonly TextBox filters;
            private readonly CheckBox headroom;
            private readonly Label summary;
            public CurveEditor(TabPage page, AudioCurve curve)
            {
                ComboBox preset = Put(page,new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList },16,57,138,32);
                preset.Items.AddRange(HeadsetProfile.Presets);
                preset.SelectedIndex = 0;
                Command(page,"载入预设",162,54,115,false).Click += delegate { Set(AudioCurve.Preset(preset.SelectedIndex)); };
                Command(page,"导入",505,54,95,false).Click += delegate { Transfer(false); };
                Command(page,"导出",610,54,95,false).Click += delegate { Transfer(true); };
                for (int i = 0; i < 10; i++)
                {
                    int x = 15 + i * 70;
                    Caption(page, AudioCurve.Hz[i] + " Hz",x,184,69,23).Font = new Font(page.Font.FontFamily,8.2f);
                    gains[i] = Put(page,new NumericUpDown { Minimum=-24, Maximum=12, DecimalPlaces=2, Increment=0.5M,
                        Font = new Font(page.Font.FontFamily,8.5f), AccessibleName=AudioCurve.Hz[i]+" Hz dB" },x,208,66,28);
                    gains[i].ValueChanged += delegate { Update(); };
                }
                Put(page,new BandPlot(gains),15,96,700,86);
                Caption(page,"前级 (dB)",16,237,104,32);
                preamp = Number(page,-60,12,116,240);
                preamp.DecimalPlaces = 2;
                preamp.Increment = 0.5M;
                headroom = Check(page,"自动预留增益余量",true,235,236,230);
                summary = Caption(page,"",473,237,245,34);
                summary.ForeColor = Teal;
                Caption(page,"参数滤波器  ·  可选，每行一个，可叠加在十段 EQ 上",16,270,670,28);
                filters = Put(page,new TextBox { Multiline=true, ScrollBars=ScrollBars.Both, WordWrap=false,
                    MaxLength=8192, Font = new Font("Consolas",10f), AcceptsReturn=true },16,302,689,72);
                Command(page,"添加峰值滤波器",16,383,160,false).Click += delegate {
                    filters.AppendText((filters.TextLength == 0 ? "" : Environment.NewLine) + "Filter: ON PK Fc 1000 Hz Gain 0 dB Q 1.0");
                };
                preamp.ValueChanged += delegate { Update(); };
                filters.TextChanged += delegate { Update(); };
                headroom.CheckedChanged += delegate { Update(); };
                Set(curve);
            }
            private void Update()
            {
                try { summary.Text = Read().Render().Split('\r')[0].Replace("Preamp:", "实际前级"); }
                catch (FormatException) { summary.Text = "请检查参数"; }
            }
            public AudioCurve Read()
            {
                AudioCurve c = new AudioCurve { Preamp=(double)preamp.Value, Filters=filters.Text, Headroom=headroom.Checked };
                for (int i=0;i<gains.Length;i++) c.Gains[i]=(double)gains[i].Value;
                c.Render();
                return c;
            }
            private void Set(AudioCurve c)
            {
                for (int i=0;i<gains.Length;i++) gains[i].Value=(decimal)c.Gains[i];
                preamp.Value=(decimal)c.Preamp;
                filters.Text=c.Filters;
                headroom.Checked=c.Headroom;
                Update();
            }
            private void Transfer(bool save)
            {
                using (FileDialog dialog = save ? (FileDialog)new SaveFileDialog() : new OpenFileDialog())
                {
                    dialog.Filter = "Equalizer APO (*.txt)|*.txt";
                    if (dialog.ShowDialog(filters.FindForm()) != DialogResult.OK) return;
                    try
                    {
                        if (save) File.WriteAllText(dialog.FileName,Read().Render(),new System.Text.UTF8Encoding(false));
                        else
                        {
                            if (new FileInfo(dialog.FileName).Length > 65536) throw new FormatException("文件超过 64 KB。");
                            AudioCurve imported = AudioCurve.Parse(File.ReadAllText(dialog.FileName));
                            imported.Render();
                            Set(imported);
                        }
                    }
                    catch (Exception ex) { MessageBox.Show(filters.FindForm(),ex.Message,"EQ 文件"); }
                }
            }
        }
    }
}
