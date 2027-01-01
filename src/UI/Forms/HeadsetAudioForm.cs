// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 耳机音效窗口。统一使用 FerrisPulse 的标题栏、卡片及缩放机制，各组设置独立提交。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public sealed partial class HeadsetAudioForm : DpiAwareForm
    {
        private readonly MouseBatteryInfo device;
        private readonly Label notice;
        private readonly Panel indicator = new Panel { BackColor = Accent };
        private int current;
        private readonly CurveEditor playback, recording;
        private readonly EndpointMenu speakers, microphones;
        private readonly ModernDarkDropdown noiseMode;
        private readonly ModernCheckBox enabled, automatic, mute, restore;
        private readonly TactileSmoothSliderControl level;
        private readonly ModernProgressBar meter;
        private readonly TextBox rules;
        private readonly System.Windows.Forms.Timer peakTimer = new System.Windows.Forms.Timer();
        private HeadsetEndpoint.Microphone microphone;
        private readonly ModernButton setMic;
        private readonly List<RoundedCard> pages = new List<RoundedCard>();
        private readonly List<ModernButton> navigation = new List<ModernButton>();
        private readonly Dictionary<Control,Rectangle> layout = new Dictionary<Control,Rectangle>();
        private readonly ToolTip tips = new ToolTip { InitialDelay = 350, ReshowDelay = 100 };
        private static readonly Color Canvas = Color.FromArgb(18,19,23);
        private static readonly Color Surface = Color.FromArgb(25,27,34);
        private static readonly Color Field = Color.FromArgb(32,36,46);
        private static readonly Color Line = Color.FromArgb(45,50,62);
        private static readonly Color Ink = Color.FromArgb(235,240,250);
        private static readonly Color Muted = Color.FromArgb(155,167,189);
        private static readonly Color Accent = Color.FromArgb(0,230,118);

        private static T Put<T>(Control host, T item, int x, int y, int w, int h) where T : Control
        {
            item.SetBounds(x,y,w,h);
            host.Controls.Add(item);
            return item;
        }

        private static Label Caption(Control host, string text, int x, int y, int w, int h)
        {
            return Put(host, new Label { Text = text, TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Muted, AutoEllipsis = true, UseMnemonic = false }, x,y,w,h);
        }

        private static void Title(Control host, string text, int y)
        {
            Label title = Caption(host,text,22,y,510,26);
            title.Font = new Font("Microsoft YaHei UI",10f,FontStyle.Bold);
            title.ForeColor = Ink;
        }

        private static void Style(ModernButton b, bool selected)
        {
            b.NormalColor = selected ? Color.FromArgb(20,56,45) : Field;
            b.HoverColor = selected ? Color.FromArgb(22,71,52) : Color.FromArgb(45,52,68);
            b.PressedColor = Color.FromArgb(24,29,37);
            b.BorderColor = selected ? Color.FromArgb(26,103,74) : Color.Transparent;
            b.TextColor = selected ? Accent : Color.FromArgb(200,210,225);
            b.Invalidate();
        }

        private static ModernButton Command(Control host, string text, int x, int y, int w, bool primary)
        {
            var b = new ActionButton { Text = text, AccessibleName = text, CornerRadius = 7,
                Font = new Font("Microsoft YaHei UI",9f,primary ? FontStyle.Bold : FontStyle.Regular) };
            if (primary) b.TextColor = Color.FromArgb(10,24,15);
            else Style(b,false);
            b.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    b.InvokeClick();
                }
            };
            return Put(host,b,x,y,w,34);
        }

        private sealed class ActionButton : ModernButton
        {
            public void InvokeClick() { OnClick(EventArgs.Empty); }
        }

        private static ModernCheckBox Check(Control host, string text, bool value, int x, int y, int w)
        {
            var c = new ModernCheckBox { Text = text, ForeColor = Ink, Checked = value, AccessibleName = text };
            c.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Space) { e.SuppressKeyPress = true; c.Checked = !c.Checked; }
            };
            return Put(host,c,x,y,w,30);
        }

        private static TextBox Editor(Control host, int x, int y, int w, int h, int limit)
        {
            var card = Put(host,new RoundedCard { CardColor=Canvas, BorderColor=Line, CornerRadius=7 },x,y,w,h);
            var box=Put(card,new TextBox { BorderStyle=BorderStyle.None, BackColor=Canvas, ForeColor=Ink,
                Font=new Font("Consolas",10f), Multiline=true, MaxLength=limit, AcceptsReturn=true,
                ScrollBars=ScrollBars.None },12,10,w-24,h-20);
            return box;
        }

        private RoundedCard Page(string title, int x, int width)
        {
            int index = pages.Count;
            var button = Command(this,title,x,62,width,false);
            button.Click += delegate { SelectPage(index); };
            navigation.Add(button);
            var page = Put(this,new RoundedCard { CardColor=Surface, BorderColor=Line, CornerRadius=11,
                ForeColor=Ink, Visible=false },18,110,684,442);
            pages.Add(page);
            return page;
        }

        private void SelectPage(int index)
        {
            if (index != 1) StopMonitor();
            if (index == 3) { RefreshSetup(); if (download == null) notice.Text = ConnectionText(false); }
            current=index;
            for (int i=0;i<pages.Count;i++)
            {
                pages[i].Visible = i == index;
                ModernButton button=navigation[i];
                button.NormalColor=Canvas;
                button.HoverColor=Field;
                button.BorderColor=Color.Transparent;
                button.TextColor=i==index ? Accent : Muted;
                button.Invalidate();
            }
            PositionIndicator();
            peakTimer.Enabled = index == 1 && microphone != null;
        }

        private void PositionIndicator()
        {
            var tab=navigation[current];
            indicator.SetBounds(tab.Left+Scale(12),Scale(99),tab.Width-Scale(24),Math.Max(2,Scale(2)));
            indicator.BringToFront();
        }

        private sealed class EndpointMenu : ModernDarkDropdown
        {
            public bool LostSelection;
            public readonly List<HeadsetEndpoint> Devices = new List<HeadsetEndpoint>();
            public HeadsetEndpoint Current { get { return SelectedIndex > 0 ? Devices[SelectedIndex-1] : null; } }
        }

        private EndpointMenu Endpoint(Control page, bool capture, Guid selected)
        {
            Caption(page, capture ? "录音设备" : "播放设备",22,20,100,34);
            var box = Put(page,new EndpointMenu { BackColor=Surface },capture ? 142 : 116,20,capture ? 382 : 394,34);
            box.Items.Add("不处理此设备");
            try
            {
                int matches = 0, paired = 0;
                foreach (HeadsetEndpoint ep in HeadsetEndpoint.List(capture))
                {
                    box.Devices.Add(ep);
                    box.Items.Add(ep.Name);
                    if (ep.Id == selected) box.SelectedIndex = box.Devices.Count;
                    if (HeadsetEndpoint.SameReceiver(device.HardwareId,ep.DevicePath))
                    { matches++; paired = box.Devices.Count; }
                }
                for (int i=0;i<box.Devices.Count;i++)
                {
                    string name=box.Devices[i].Name;
                    if (box.Devices.FindAll(delegate(HeadsetEndpoint ep) { return ep.Name==name; }).Count>1)
                        box.Items[i+1]=box.Devices[i].ToString();
                }
                if (matches == 1 && selected == Guid.Empty && !HeadsetAudio.HasProfile) box.SelectedIndex = paired;
                box.LostSelection = selected != Guid.Empty && box.SelectedIndex == 0;
                if (box.LostSelection) notice.Text = "原设备已断开，请重新选择。";
                box.SelectedIndexChanged += delegate { box.LostSelection=false; };
            }
            catch (Exception ex) { notice.Text = ex.Message; }
            return box;
        }

        public HeadsetAudioForm(MouseBatteryInfo target) : this(target,0f) { }

        public HeadsetAudioForm(MouseBatteryInfo target, float scale) : base(scale)
        {
            device = target;
            Font = new Font("Microsoft YaHei UI",9f);
            BackColor = Canvas;
            ForeColor = Ink;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            ClientSize = new Size(720,620);
            notice = Caption(this,"",20,559,442,52);
            notice.TextChanged += delegate { tips.SetToolTip(notice,notice.Text); };
            notice.Cursor=Cursors.Hand;
            notice.Click+=delegate { SelectPage(3); };
            Controls.Add(indicator);
            HeadsetProfile profile;
            try { profile = HeadsetAudio.Load(); }
            catch (Exception ex) { profile = new HeadsetProfile(); notice.Text = "读取失败：" + ex.Message; }
            enabled = Check(this,"启用 EQ",profile.Enabled,607,64,95);
            var output = Page("耳机",18,110);
            var input = Page("麦克风",132,110);
            var controls=Put(input,new Panel { BackColor=Surface },12,12,660,418);
            var tune=Put(input,new Panel { BackColor=Surface, Visible=false },12,12,660,418);
            var games = Page("应用预设",246,110);
            var setup = Page("接入",360,110);
            speakers = Endpoint(output,false,profile.Output);
            microphones = Endpoint(controls,true,profile.Input);
            playback = new CurveEditor(output,profile.Playback,profile.CustomPlayback,profile.CustomPlayback2,tips,null,notice);
            recording = new CurveEditor(tune,profile.Recording,profile.CustomRecording,profile.CustomRecording2,tips,controls,notice);
            Command(controls,"高级调音  ›",538,20,124,false).Click+=delegate { controls.Visible=false; tune.Visible=true; };
            Command(tune,"‹  返回麦克风",22,20,140,false).Click+=delegate { tune.Visible=false; controls.Visible=true; };
            Caption(tune,"麦克风均衡器",190,20,150,34).ForeColor=Ink;
            Caption(controls,"降噪",354,271,49,34).ForeColor=Ink;
            Caption(tune,"降噪",354,20,49,34).ForeColor=Ink;
            noiseMode=Put(controls,new ModernDarkDropdown { BackColor=Surface, AccessibleName="麦克风降噪" },450,271,212,34);
            var advancedNoise=Put(tune,new ModernDarkDropdown { BackColor=Surface, AccessibleName="麦克风降噪" },450,20,212,34);
            foreach (var menu in new[] {noiseMode,advancedNoise}) {
                foreach (string name in HeadsetProfile.NoiseNames) menu.Items.Add(name);
                menu.SelectedIndex=profile.NoiseMode;
            }
            noiseMode.SelectedIndexChanged+=delegate { advancedNoise.SelectedIndex=noiseMode.SelectedIndex; };
            advancedNoise.SelectedIndexChanged+=delegate { noiseMode.SelectedIndex=advancedNoise.SelectedIndex; };
            SetupListening(output,tune,controls);
            foreach (int y in new int[] { 72,161,246,329 })
                Put(controls,new Panel { BackColor=Line },22,y,640,1);
            Caption(controls,"输入音量",22,86,90,34).ForeColor=Ink;
            level = Put(controls,new TactileSmoothSliderControl(),142,86,215,34);
            var valueText = Caption(controls,"—",365,86,54,34);
            valueText.ForeColor = Ink;
            level.ValueChanged += delegate { valueText.Text=level.Value + "%"; };
            mute = Check(controls,"静音",false,432,88,84);
            setMic = Command(controls,"应用音量",538,86,124,false);
            setMic.Click += delegate {
                try { microphone.Apply((int)level.Value,mute.Checked); notice.Text = "已更新所选麦克风的系统音量和静音。"; }
                catch (Exception ex) { notice.Text = ex.Message; }
            };
            Caption(controls,"说话时查看电平",142,120,112,25);
            meter = Put(controls,new ModernProgressBar { TrackColor=Field, ProgressColor=Accent },270,129,254,7);
            Caption(controls,"声音风格",22,271,96,34).ForeColor=Ink;
            peakTimer.Interval = 125;
            peakTimer.Tick += delegate {
                try { if (microphone != null) meter.Value = Math.Max(0,microphone.Peak); }
                catch { ReleaseMic(); notice.Text = "麦克风已断开，请重新选择。"; }
            };
            microphones.SelectedIndexChanged += delegate { BindMic(); };
            BindMic();
            valueText.Text = microphone == null ? "—" : level.Value + "%";
            microphones.SelectedIndexChanged += delegate { valueText.Text = microphone == null ? "—" : level.Value + "%"; };
            if (target.Capabilities != null && target.Capabilities.SupportsSidetone)
            {
                int last, auto;
                bool saved = DriverStateStore.TryLoadCustomActionValue(target.DeviceId,"sidetone",out last);
                bool remember = DriverStateStore.TryLoadCustomActionValue(target.DeviceId,"restoreSidetone",out auto) && auto == 1;
                Caption(controls,"耳机返听",22,175,100,34).ForeColor=Ink;
                var choices = Put(controls,new ModernDarkDropdown { BackColor=Surface },142,175,165,34);
                for (int i = 0; i <= 100; i += 10) choices.Items.Add(i == 0 ? "关闭" : i + "%");
                choices.SelectedIndex = saved && last >= 0 && last <= 100 ? last / 10 : 1;
                restore = Check(controls,"重连时恢复",remember,354,177,138);
                var apply = Command(controls,"应用返听",538,175,124,false);
                var info = Caption(controls, "在耳机里听到自己的声音，不影响对方听到的音量。",142,210,520,25);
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
                                info.Text = ok ? "已确认  " + value + "%" : "未确认，请检查连接";
                                if (!ok) notice.Text = "未收到完整确认，请检查耳机、串口占用及连接状态。";
                            });
                        }
                        catch (InvalidOperationException) { }
                    });
                };
            }
            else Caption(controls,"此设备暂不支持耳机返听。",22,183,630,34);

            automatic = Check(games,"按应用切换耳机 EQ",profile.Automatic,22,20,420);
            Command(games,"插入示例",548,18,114,false).Click += delegate {
                rules.AppendText((rules.TextLength == 0 ? "" : Environment.NewLine) + "cs2.exe = 电竞\r\nQQMusic.exe = 流行");
            };
            Caption(games,"每行一条规则，排在前面的优先。退出应用后恢复原来的耳机 EQ。",22,60,636,30);
            rules = Editor(games,22,108,640,256,4096);
            rules.Text = HeadsetProfile.DisplayRules(profile.Rules);
            Caption(games,String.Join("  /  ",HeadsetProfile.Styles),22,382,640,34);

            BuildDiagnostics(setup);
            setupAction = Command(setup,"安装 Equalizer APO",467,376,195,true);
            Command(setup,"来源  ·  SourceForge 官方项目页 ↗",22,376,261,false).Click += delegate {
                try { System.Diagnostics.Process.Start(ApoSource); }
                catch (Exception ex) { notice.Text=ex.Message; }
            };
            versionLabel = Caption(setup,"1.4.2   /   x64   /   12 MB",295,376,170,34);
            selector = Command(setup,"选择设备 ↗",298,376,154,false);
            selector.Click += delegate {
                try {
                    using (System.Diagnostics.Process.Start(SelectorStartInfo(ApoInstallPath()))) { }
                } catch (System.ComponentModel.Win32Exception ex) {
                    notice.Text = ex.NativeErrorCode == 1223 ? "已取消打开设备选择器。" : ex.Message;
                } catch (Exception ex) { notice.Text = ex.Message; }
            };
            enabled.CheckedChanged += delegate { if (installed) { UpdateConnection(); notice.Text=ConnectionText(false); } };
            Activated += delegate { RefreshSetup(); };
            FormClosed += delegate { if (download != null) download.CancelAsync(); };
            setupAction.Click += delegate {
                try
                {
                    string action = setupAction.Text;
                    UpdateConnection();
                    if (action != setupAction.Text || download != null || linked) {
                        notice.Text = ConnectionText(false);
                        return;
                    }
                    if (!installed) { InstallApo(); return; }
                    HeadsetAudio.LinkInstalled();
                    UpdateConnection();
                    notice.Text = ConnectionText(false);
                }
                catch (Exception ex) { notice.Text = ex.Message; }
            };

            Command(this,"关闭",479,569,85,false).Click += delegate { Close(); };
            Command(this,"保存设置",574,569,128,true).Click += delegate {
                try
                {
                    HeadsetProfile p = new HeadsetProfile {
                        Output = Selected(speakers), Input = Selected(microphones), Playback = playback.Read(),
                        CustomPlayback = playback.Slots[0], CustomRecording = recording.Slots[0],
                        CustomPlayback2 = playback.Slots[1], CustomRecording2 = recording.Slots[1],
                        Recording = recording.Read(), Enabled = enabled.Checked, NoiseMode = noiseMode.SelectedIndex,
                        Automatic = automatic.Checked, Rules = rules.Text
                    };
                    listenTimer.Stop();
                    string result = HeadsetAudio.Apply(p);
                    playDirty = micDirty = comparing = false;
                    Style(compareButton,false);
                    UpdateConnection();
                    notice.Text = linked && !p.Enabled ? result : ConnectionText(true);
                }
                catch (Exception ex) { notice.Text = "未完成应用：" + ex.Message; }
            };
            UpdateConnection();
            if (notice.Text.Length==0) notice.Text=ConnectionText(false);
            AddHelp(output,tune,controls,games,setup);
            // Keep the rounded border clear while aligning both microphone views to the same grid.
            foreach (Panel pane in new Panel[] { controls,tune })
                foreach (Control child in pane.Controls)
                    child.Location=new Point(child.Left-pane.Left,child.Top-pane.Top);
            SelectPage(0);
            CaptureLayout(this);
            modernChromeTitlePadLeftBase = 18;
            AttachModernChrome("耳机音效  ·  " + target.DisplayName);
            if (!String.IsNullOrEmpty(HeadsetAudio.LastError)) notice.Text = HeadsetAudio.LastError;
        }

        private string MicNotice(string text)
        {
            if (!enabled.Checked) return "EQ 已关闭，麦克风音效和降噪未启用";
            var id=Selected(microphones);
            if (id==Guid.Empty) return "未选择录音设备，麦克风音效未启用";
            string binding=ApoDiagnostics.Binding(id,true);
            if (binding!="已绑定") return "麦克风"+binding+"，音效和降噪未生效  ›";
            return text;
        }

        private string ConnectionText(bool saved)
        {
            if (installed && !linked) return (saved ? "已保存到本机  ·  " : "") + status + "  ›";
            if (linked) return (saved ? "已保存  ·  " : "") + (status.StartsWith("绑定与配置匹配") ? "设备已匹配" : status) + "  ›";
            return (saved ? "已保存到本机  ·  " : "离线编辑  ·  ") +
                "未检测到音效配置，查看诊断  ›";
        }

        private void CaptureLayout(Control host)
        {
            foreach (Control item in host.Controls)
            {
                layout.Add(item,item.Bounds);
                if (item is Panel) CaptureLayout(item);
            }
        }

        protected override void OnApplyDpiScale(float scale)
        {
            if (layout == null || layout.Count == 0) { base.OnApplyDpiScale(scale); return; }
            SuspendLayout();
            try
            {
                ClientSize = Scale(new Size(720,620));
                foreach (var pair in layout)
                {
                    Control control = pair.Key;
                    Rectangle r = pair.Value;
                    control.SetBounds(Scale(r.X),Scale(r.Y),Scale(r.Width),Scale(r.Height));
                    var dropdown = control as ModernDarkDropdown;
                    if (dropdown != null) dropdown.DpiScale = scale;
                    var button = control as ModernButton;
                    if (button != null) button.CornerRadius = Scale(7);
                    var slider = control as TactileSmoothSliderControl;
                    if (slider != null) slider.DpiScale = scale;
                    var card = control as RoundedCard;
                    if (card != null) card.CornerRadius = Scale(card.Parent == this ? 11 : 7);
                }
                base.OnApplyDpiScale(scale);
                PositionIndicator();
            }
            finally { ResumeLayout(); }
        }

        private static Guid Selected(EndpointMenu box)
        {
            return box.Current == null ? Guid.Empty : box.Current.Id;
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
            HeadsetEndpoint ep = microphones.Current;
            if (ep == null) return;
            try
            {
                microphone = new HeadsetEndpoint.Microphone(ep);
                peakTimer.Enabled = current == 1;
                level.Value = microphone.Level;
                mute.Checked = microphone.Muted;
                setMic.Enabled = mute.Enabled = level.Enabled = true;
            }
            catch (Exception ex) { ReleaseMic(); notice.Text = ex.Message; }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed && setMic != null) { StopMonitor(); monitorTimer.Dispose(); listenTimer.Dispose(); ReleaseMic(); peakTimer.Dispose(); tips.Dispose(); }
            base.Dispose(disposing);
        }


        private sealed class Gain : TextBox
        {
            private readonly decimal minimum;
            private decimal previous;
            public decimal Value
            {
                get
                {
                    decimal d;
                    if (!Decimal.TryParse(Text,out d) || d < minimum || d > 12)
                        throw new FormatException("增益范围 " + minimum + " 至 12 dB");
                    return d;
                }
                set { previous=value; Text=value.ToString("0.##"); }
            }

            public Gain(decimal min)
            {
                minimum=min;
                BackColor=Field;
                ForeColor=Ink;
                BorderStyle=BorderStyle.None;
                TextAlign=HorizontalAlignment.Center;
                Font=new Font("Segoe UI",9f,FontStyle.Bold);
                MaxLength=7;
                Value=0;
            }
            protected override void OnEnter(EventArgs e) { base.OnEnter(e); BackColor=Field; SelectAll(); }
            protected override void OnTextChanged(EventArgs e)
            {
                decimal number;
                bool valid=Decimal.TryParse(Text,out number) && number>=minimum && number<=12;
                ForeColor=!valid ? Color.FromArgb(255,158,132) : number==0 ? Muted : Ink;
                base.OnTextChanged(e);
            }
            protected override void OnLeave(EventArgs e)
            {
                try { Value=Decimal.Round(Value,2); }
                catch (FormatException) { Value=previous; }
                base.OnLeave(e);
            }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode==Keys.Up || e.KeyCode==Keys.Down)
                {
                    decimal n;
                    if (!Decimal.TryParse(Text,out n)) n=previous;
                    Value=Math.Min(12,Math.Max(minimum,n+(e.KeyCode==Keys.Up ? 0.5M : -0.5M)));
                    e.SuppressKeyPress=true;
                }
                base.OnKeyDown(e);
            }
            public decimal ForPlot()
            {
                try { return Value; } catch (FormatException) { return previous; }
            }
        }

        private sealed class BandPlot : Control
        {
            private readonly Gain[] bands;
            private int drag=-1;
            public BandPlot(Gain[] values)
            {
                bands=values;
                DoubleBuffered=true;
                Cursor=Cursors.Hand;
                BackColor=Surface;
                AccessibleName="拖动调整增益，双击还原，底部可输入精确数值";
                foreach (var field in bands) field.TextChanged+=delegate { Invalidate(); };
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                float unit=Width/640f;
                float h=Height-20*unit, top=10*unit, bottom=top+h;
                PointF[] pts=new PointF[10];
                using (Pen grid=new Pen(Color.FromArgb(39,44,55)))
                using (Pen zero=new Pen(Color.FromArgb(63,76,88)))
                using (Pen curve=new Pen(Accent,2*unit))
                using (Brush dot=new SolidBrush(Accent))
                using (Brush inner=new SolidBrush(Surface))
                using (var fill=new LinearGradientBrush(ClientRectangle,Color.FromArgb(83,0,222,128),Color.FromArgb(0,0,222,128),90f))
                using (var area=new GraphicsPath())
                {
                    for(int j=0;j<4;j++)
                    {
                        float y=top+j*h/3;
                        g.DrawLine(j==1?zero:grid,0,y,Width,y);
                    }
                    for(int i=0;i<10;i++)
                    {
                        float x=(i+.5f)*Width/10;
                        float y=top+(12-(float)bands[i].ForPlot())*h/36;
                        pts[i]=new PointF(x,y);
                        g.DrawLine(grid,x,top,x,bottom);
                    }
                    area.AddLines(pts);
                    area.AddLine(pts[9].X,bottom,pts[0].X,bottom);
                    area.CloseFigure();
                    g.FillPath(fill,area);
                    g.DrawLines(curve,pts);
                    for(int i=0;i<10;i++)
                    {
                        var p=pts[i];
                        float r=(i==drag?7:5)*unit;
                        g.FillEllipse(dot,p.X-r,p.Y-r,r*2,r*2);
                        if (i!=drag) g.FillEllipse(inner,p.X-r*.56f,p.Y-r*.56f,r*1.12f,r*1.12f);
                    }
                }
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                if(e.Button!=MouseButtons.Left) return;
                drag=Math.Max(0,Math.Min(9,e.X*10/Width));
                if(e.Clicks==2) { bands[drag].Value=0; drag=-1; Invalidate(); return; }
                Capture=true;
                OnMouseMove(e);
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                if(drag<0 || !Capture || e.Button!=MouseButtons.Left) return;
                decimal inset=Width/64M;
                decimal db=12M-36M*(e.Y-inset)/(Height-2*inset);
                bands[drag].Value=Math.Max(-24M,Math.Min(12M,Math.Round(db*2)/2M));
            }
            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                if (!Capture) { drag=-1; Invalidate(); }
                base.OnMouseCaptureChanged(e);
            }
            protected override void OnMouseUp(MouseEventArgs e) { Capture=false; }
        }

        private sealed class CurveEditor
        {
            private readonly Gain[] gains=new Gain[10];
            private readonly Gain preamp;
            private readonly ModernCheckBox headroom;
            private readonly Label summary;
            private readonly TextBox filters;
            private readonly ModernButton[] presets;
            internal event Action Edited;
            private readonly ModernButton advanced;
            private bool editing;
            private bool setting;


            private readonly AudioCurve[] templates;
            public readonly AudioCurve[] Slots;
            private int selectedSlot = -1;
            private string source;
            private readonly ModernDarkDropdown quick;
            private bool syncing;

            public CurveEditor(Control page, AudioCurve curve, AudioCurve first, AudioCurve second, ToolTip tips, Control basic, Label feedback)
            {
                bool voice = basic != null;
                Slots = new AudioCurve[] { first,second };
                string[] names = voice ? AudioCurve.VoiceNames : HeadsetProfile.Styles;
                templates = new AudioCurve[names.Length-2];
                for (int i=0;i<templates.Length;i++)
                    templates[i]=voice ? AudioCurve.MicrophonePreset(i) : HeadsetProfile.BuiltIn(HeadsetProfile.StyleIds[i]);
                presets=new ModernButton[names.Length];
                if (voice) {
                    quick=Put(basic,new ModernDarkDropdown {BackColor=Surface,AccessibleName="声音风格"},142,271,180,34);
                    foreach (string name in names) quick.Items.Add(name);

                    quick.SelectedIndexChanged+=delegate {
                        if (syncing || quick.SelectedIndex<0) return;
                        if (quick.SelectedIndex<presets.Length) ((ActionButton)presets[quick.SelectedIndex]).InvokeClick();
                        else Update(false);
                    };
                }
                for (int i=0;i<names.Length;i++) {
                    int index=i;
                    const int cols=5;
                    const int step=130;
                    presets[i]=Command(page,names[i],22+(i%cols)*step,64+(i/cols)*43,step-10,false);
                    EventHandler choose=delegate {
                        try {
                            if (index<templates.Length) Set(templates[index]);
                            else {
                                int slot=index-templates.Length;
                                if (Slots[slot]==null) Store(slot,feedback);
                                Set(Slots[slot]);
                            }
                        } catch (FormatException ex) { feedback.Text=ex.Message; }
                    };
                    presets[i].Click+=choose;
                    if (i>=templates.Length) {
                        string hint="空位会复制当前曲线。选中后可直接调整，点击「保存设置」保留。";
                        tips.SetToolTip(presets[i],hint);
                    }
                }
                var more = Put(page,new ModernDarkDropdown { BackColor=Surface },voice ? 202 : 326,389,voice ? 290 : 166,34);
                foreach (string action in new string[] { "曲线选项","存入自定义 1","存入自定义 2","导入曲线","导出曲线" }) more.Items.Add(action);
                more.SelectedIndex=0;
                more.SelectedIndexChanged+=delegate {
                    int action=more.SelectedIndex;
                    if (action<=0) return;
                    more.SelectedIndex=0;
                    try {
                        if (action<=2) Store(action-1,feedback);
                        else Transfer(action==4);
                    } catch (FormatException ex) { feedback.Text=ex.Message; }
                };
                int offset=voice ? 0 : 40;
                int extra=44-offset;
                var graphic=Put(page,new Panel { BackColor=Surface },22,109+offset,640,178+extra);
                var detail=Put(page,new Panel { BackColor=Surface, Visible=false },22,109+offset,640,178+extra);
                for(int i=0;i<10;i++)
                {
                    int hz=AudioCurve.Hz[i];
                    string band=hz>=1000 ? (hz/1000)+"k" : hz.ToString();
                    Caption(graphic,band,i*64,117+extra,64,23).TextAlign=ContentAlignment.MiddleCenter;
                    gains[i]=Put(graphic,new Gain(-24){AccessibleName=hz+" Hz dB"},i*64+6,146+extra,52,22);
                    gains[i].TextChanged+=delegate { Update(); };
                }
                Put(graphic,new BandPlot(gains),0,0,640,116+extra);
                filters=Editor(detail,0,6,640,120+extra,8192);
                Command(detail,"添加峰值滤波器",0,136+extra,148,false).Click+=delegate {
                    filters.AppendText((filters.TextLength==0 ? "" : Environment.NewLine)+"Filter: ON PK Fc 1000 Hz Gain 0 dB Q 1.0");
                    filters.Focus();
                };
                Caption(detail,"每行一个滤波器，与十段 EQ 叠加。",163,136+extra,475,34);
                Put(page,new Panel { BackColor=Line },20,331,644,1);
                Caption(page,"前级增益",22,343,75,32);
                preamp=Put(page,new Gain(-60){AccessibleName="前级增益 dB"},117,350,65,22);
                Caption(page,"dB",190,343,35,32);
                headroom=Check(page,"自动预留余量",true,246,344,185);
                summary=Caption(page,"",418,343,222,32);
                summary.TextAlign=ContentAlignment.MiddleRight;
                summary.ForeColor=Accent;
                advanced=Command(page,"高级滤波器",534,389,128,false);
                advanced.Click+=delegate {
                    editing=!editing;
                    graphic.Visible=!editing;
                    detail.Visible=editing;
                    Update(false);
                };
                preamp.TextChanged+=delegate { Update(); };
                filters.TextChanged+=delegate { Update(); };
                headroom.CheckedChanged+=delegate { Update(); };
                Set(curve);
            }

            private void Update(bool changed = true)
            {
                if (setting) return;
                if (changed && Edited != null) Edited();
                advanced.Text=editing ? "返回曲线" : (String.IsNullOrWhiteSpace(filters.Text) ? "高级滤波器" : "高级滤波器 · 已设");
                foreach (var b in presets) Style(b,false);

                try
                {
                    var current=Read();
                    string rendered=current.Render();
                    summary.Text=rendered.Split('\r')[0].Replace("Preamp:", "实际前级  ");
                    int match=-1;
                    if (selectedSlot>=0) {
                        if (changed) Slots[selectedSlot]=current;
                        match=templates.Length+selectedSlot;
                    }
                    else for(int i=0;i<templates.Length;i++) {
                        if (templates[i].Render()==rendered && current.Preamp==0 && current.Headroom) { match=i; break; }
                    }
                    if (match>=0) {
                        Style(presets[match],true);
                    }
                    if (quick!=null) {
                        syncing=true;
                        try {
                            if (match<0 && quick.Items.Count==presets.Length) quick.Items.Add("手动调音");
                            quick.SelectedIndex=match>=0 ? match : presets.Length;
                            if (match>=0 && quick.Items.Count>presets.Length) quick.Items.RemoveAt(presets.Length);
                        }
                        finally { syncing=false; }
                    }
                }
                catch (FormatException) { summary.Text="请检查增益或滤波器"; }
            }
            public AudioCurve Read()
            {
                AudioCurve c = new AudioCurve { EposKey=source, Preamp=(double)preamp.Value, Filters=filters.Text, Headroom=headroom.Checked };
                for (int i=0;i<gains.Length;i++) c.Gains[i]=(double)gains[i].Value;
                c.Render();
                return c;
            }
            private void Store(int slot,Label feedback)
            {
                var snapshot=Read();
                selectedSlot=slot;
                source=snapshot.EposKey=slot==0 ? "user1" : "user2";
                Slots[slot]=snapshot;
                Update(false);
                feedback.Text="已暂存到自定义 " + (slot+1) + "，点击「保存设置」保留。";
            }
            private void Set(AudioCurve c)
            {
                setting=true;
                source=c.EposKey;
                selectedSlot=Array.IndexOf(Slots,c);
                if (selectedSlot<0 && c.EposKey=="user1" && Slots[0]!=null) selectedSlot=0;
                if (selectedSlot<0 && c.EposKey=="user2" && Slots[1]!=null) selectedSlot=1;
                for (int i=0;i<gains.Length;i++) gains[i].Value=(decimal)c.Gains[i];
                preamp.Value=(decimal)c.Preamp;
                filters.Text=c.Filters;
                headroom.Checked=c.Headroom;
                setting=false;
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
