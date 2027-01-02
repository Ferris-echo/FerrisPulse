// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 试听默认关闭，仅用户点击后打开，离开麦克风页面即停。
using System;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public sealed partial class HeadsetAudioForm
    {
        private HeadsetEndpoint.MonitorSession monitor;
        private ModernButton monitorButton,returnButton;
        private bool systemTest;
        private Label monitorHint;
        private TactileSmoothSliderControl monitorVolume;
        private readonly Timer monitorTimer = new Timer { Interval = 120 };
        private Label monitorMeter;
        private Panel systemPanel,setupPanel;
        private Label compareHint;
        private int previewStarted;

        private int micCheck;
        private ModernButton plainMic, testMic, noiseBypass;
        private int SelectedNoise { get { return noiseMode.SelectedIndex==1 ? RnNoise.Mode : 0; } }
        private int verifiedNoise=-1;
        private ModernButton muteReturn;
        private Label testResult;
        private bool retriedCapture, refreshAfterWrite, refreshOnRestore;
        private string initialDelta, failedReading;
        private Guid failedMic;
        private const string localGuide="试听只在耳机里播放。要检查通话效果，请到「诊断 → 麦克风测试」。";
        private void PreviewLocally()
        {
            var voice=recording.Read();
            if (micCheck==1) voice=voice.MicComparison(false);
            int mode=micCheck==1 || micCheck==3 ? 0 : SelectedNoise;
            monitor.LocalFilter=new MicPreviewFilter(voice,mode);
            if (micCheck==0) ShowWrittenNoise(mode);
            else verifiedNoise=mode;
            notice.Text="试听中 · 保存后保留设置。";
        }
        private int baseline, measureStart=-1;
        private const string testGuide="持续发声，按住测试约 4 秒。可能短暂停顿，衰减会影响通话。";

        internal static bool NeedsCaptureRetry(double delta,bool retried)
        {
            return !retried && Math.Abs(delta)<5;
        }

        private void MeasureInput()
        {
            if (measureStart<0 || micCheck!=2 || monitor==null) return;
            var level=monitor.InputLevel;
            if (level.Completed-measureStart<13) return;
            measureStart=-1;
            int after=level.TenthsDb;
            if (baseline < -700) {
                testResult.Text="测试前输入过低，无法判断。持续发声一秒后再按住测试。";
                return;
            }
            double diff=(after-baseline)/10.0;
            string delta=diff.ToString("+0.0;-0.0;0.0")+" dB";
            if (NeedsCaptureRetry(diff,retriedCapture)) {
                initialDelta=delta;
                retriedCapture=refreshOnRestore=true;
                measureStart=0;
                monitor.RefreshCapture();
                testResult.Text="首次 "+delta+"，重开返听复测中，请继续按住并发声。";
                return;
            }
            bool expected=Math.Abs(diff+24)<=6 && after>-960;
            if (retriedCapture && expected) refreshAfterWrite=true;
            string prefix=retriedCapture ? "首次 "+initialDelta+"，重开 "+delta : "输入变化 "+delta;
            if (expected || (retriedCapture && Math.Abs(diff)<5)) {
                failedMic=expected ? Guid.Empty : Selected(microphones);
                failedReading=expected ? null : prefix;
            }
            testResult.Text=prefix+" · "+(expected ? "接近预期，松开恢复" :
                Math.Abs(diff)<5 ? "未测到衰减，通话音效可能未生效" : "结果不确定，请用稳定声源复测");
        }

        private void ShowWrittenNoise(int mode)
        {
            verifiedNoise=mode;
            if (noiseBypass!=null) noiseBypass.Enabled=monitor!=null && !systemTest && mode!=0;
        }
        private bool direct, hardwareBusy, stopPending, closeAfterStop;
        private int quietTicks;
        private Label modeLabel;
        private void SetupMicCompare(Control page)
        {
            Caption(page,"对比",22,349,90,34).ForeColor=Ink;
            plainMic=Command(page,"按住听原声",142,349,250,false);
            noiseBypass=Command(page,"按住关降噪",410,349,252,false);
            compareHint=Caption(page,"开始试听后，按住按钮比较，松开恢复。",142,385,520,26);
            muteReturn=Command(systemPanel,"按住静音",22,226,178,false);
            testMic=Command(systemPanel,"按住测试 −24 dB",214,226,222,false);
            testResult=Caption(systemPanel,testGuide,22,272,616,36);
            tips.SetToolTip(muteReturn,"只静音这条软件返听，不影响录音、通话和系统音量。");
            BindPress(muteReturn,delegate(bool down) {
                if (monitor==null) return;
                monitor.MuteReturn=down;
                Style(muteReturn,down);
                testResult.Text=down ? "软件返听已静音。仍有电子回声时，请检查其他监听来源。" : testGuide;
            });
            BindPress(noiseBypass,delegate(bool down) { MicHold(3,down); });
            BindPress(plainMic,delegate(bool down) { MicHold(1,down); });
            BindPress(testMic,delegate(bool down) { MicHold(2,down); });
            Deactivate+=delegate {
                if (monitor!=null) monitor.MuteReturn=false;
                Style(muteReturn,false);
                MicHold(micCheck,false);
            };
            enabled.CheckedChanged+=delegate {
                if (direct || hardwareBusy) StopMonitor();
                UpdateMonitorMode();
            };
            UpdateMonitorMode();
        }

        private void MicHold(int kind,bool down)
        {
            if ((kind==2 && !systemTest) || kind==0 || (down && (monitor==null || micCheck!=0)) || (!down && micCheck!=kind)) return;
            if (kind==2 && down) {
                retriedCapture=false;
                var level=monitor.InputLevel;
                baseline=level.Completed>=6 ? level.TenthsDb : -1200;
                testResult.Text="请持续发声并按住约 4 秒，松开恢复。";
            }
            if (!down && kind==2 && measureStart>=0) testResult.Text=retriedCapture ? "首次 "+initialDelta+"，重开后复测未完成。" : "按住时间过短，请保持约 4 秒。";
            measureStart=-1;
            micCheck=down ? kind : 0;
            Style(kind==1 ? plainMic : kind==3 ? noiseBypass : testMic,down);
            busyRetries=0;
            Audition();
        }

        private void UpdateMonitorMode()
        {
            bool eq=enabled.Checked;
            bool supports=device.Capabilities!=null && device.Capabilities.SupportsSidetone;
            bool local=monitor!=null && !systemTest;
            bool testing=monitor!=null && systemTest;
            modeLabel.Text=eq ? "试听音量" : "耳返音量";
            monitorButton.Enabled=!hardwareBusy && (eq || supports || direct);
            returnButton.Enabled=!hardwareBusy && !direct && eq;
            monitorVolume.Enabled=!hardwareBusy && !direct;
            plainMic.Enabled=local;
            testMic.Enabled=muteReturn.Enabled=testing;
            noiseBypass.Enabled=local && verifiedNoise==RnNoise.Mode;
            monitorButton.Text=monitorButton.AccessibleName=hardwareBusy ? "请稍候…" : direct ? "关闭耳返" :
                local ? "停止试听" : eq ? "开始试听" : "开启原声耳返";
            returnButton.Text=returnButton.AccessibleName=testing ? "停止测试" : "开始测试";
            Style(returnButton,testing);
            Style(monitorButton,local || direct);
            if (!local && !direct) { monitorButton.NormalColor=Accent; monitorButton.TextColor=Canvas; monitorButton.HoverColor=System.Drawing.Color.FromArgb(0,207,107); }
            compareHint.Text=local ? "按住比较，松开恢复。" :
                eq ? "开始试听后，按住按钮比较，松开恢复。" : "启用 EQ 后可试听和对比音效。";
            if (monitor!=null) return;
            monitorHint.Text=direct ? "原声耳返已开启，调音量前请先关闭。" :
                eq ? "试听当前音色和降噪，60 秒后自动停止。" :
                supports ? "EQ 已关闭。耳返只播放麦克风原声。" : "启用 EQ 后即可试听。";
        }

        private void SetDirect(int value)
        {
            if (hardwareBusy) { if (value==0) stopPending=true; return; }
            hardwareBusy=true;
            UpdateMonitorMode();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                bool ok=HardwareCommandBus.ExecuteCustomAction(device,"sidetone",value);
                if (ok) DriverStateStore.SaveCustomActionValue(device.DeviceId,"restoreSidetone",0);
                try {
                    BeginInvoke((Action)delegate {
                        if (IsDisposed) return;
                        hardwareBusy=false;
                        bool cancel=stopPending || enabled.Checked || current!=1 || WindowState==FormWindowState.Minimized;
                        stopPending=false;
                        // If the acknowledgement was lost, keep an explicit stop action available.
                        direct=value>0 || !ok;
                        if (value>0 && cancel) { SetDirect(0); return; }
                        if (value==0 && closeAfterStop) { closeAfterStop=false; if (ok) { Close(); return; } }
                        UpdateMonitorMode();
                        notice.Text=!ok ? "接收器未确认，请重试停止返听。" :
                            direct ? "已开启硬件原声返听。" : "已关闭硬件原声返听。";
                    });
                } catch (InvalidOperationException) {
                    if (value>0) HardwareCommandBus.ExecuteCustomAction(device,"sidetone",0);
                }
            });
        }

        private void SetupMonitor(Control page)
        {
            systemPanel=Put(pages[3],new Panel {BackColor=Surface,Visible=false},12,12,660,418);
            Caption(systemPanel,"麦克风测试",22,16,400,34).ForeColor=Ink;
            Command(systemPanel,"‹ 返回诊断",478,16,158,false).Click+=delegate {
                StopMonitor(); systemPanel.Visible=false; setupPanel.Visible=true; UpdateConnection();
            };
            Caption(systemPanel,"检查 Windows 收到的麦克风声音是否随音效设置变化。",22,68,614,30).ForeColor=Ink;
            Caption(systemPanel,"1. 请避开通话时段。点击「开始测试」，听听系统收到的麦克风声音。",22,107,614,30);
            Caption(systemPanel,"2. 保持声音稳定，按住下方的衰减按钮约 4 秒，松开恢复。",22,141,614,30);
            Caption(systemPanel,"3. 声音明显变小，说明系统收到了音量调整。各通话软件可能另有处理。",22,175,614,30);
            returnButton=Command(systemPanel,"开始测试",454,226,182,false);
            monitorMeter=Caption(systemPanel,"",22,316,614,30);
            Caption(systemPanel,"测试使用麦克风页的试听音量，不保存录音。离开本页即停止。",22,360,614,32);
            modeLabel=Caption(page,"试听音量",22,266,90,34);
            modeLabel.ForeColor=Ink;
            monitorHint=Caption(page,"",142,303,520,26);
            monitorButton=Command(page,"开始试听",490,266,172,true);
            tips.SetToolTip(monitorButton,"试听当前音色和 AI 降噪。关闭 EQ 时可开启硬件原声耳返。");
            monitorVolume=Put(page,new TactileSmoothSliderControl(),142,266,252,34);
            monitorVolume.Value=20;
            monitorVolume.AccessibleName="试听音量";
            var levelText=Caption(page,"20%",407,266,65,34);
            tips.SetToolTip(monitorMeter,"收到的麦克风峰值，单位 dBFS。越接近 0，信号越强。该读数不含试听音量。");
            monitorTimer.Tick += delegate {
                if (monitor == null) return;
                MeasureInput();
                int peak=monitor.Meter;
                quietTicks=peak<32 && micCheck==0 ? quietTicks+1 : 0;
                if (!systemTest) {
                    int remaining=Math.Max(0,60-unchecked(Environment.TickCount-previewStarted)/1000);
                    monitorHint.Text=quietTicks>=15 ? "输入过低，请放下麦克风杆并检查静音。" :
                        (micCheck==1 ? "正在听原声" : micCheck==3 ? "降噪已临时关闭" :
                        verifiedNoise==RnNoise.Mode ? "正在试听 · AI 降噪已开启" : "正在试听")+
                        "  ·  仅自己听到  ·  剩余 "+remaining+" 秒";
                    return;
                }
                monitorMeter.Text = peak==0 ? "无信号" : Math.Round(20*Math.Log10(peak/32768.0))+" dBFS";
                monitorMeter.ForeColor = peak>30000 ? System.Drawing.Color.Orange : peak<600 ? Muted : Accent;
            };
            monitorVolume.ValueChanged += delegate {
                levelText.Text = monitorVolume.Value + "%";
                if (monitor != null) monitor.Percent=monitorVolume.Value;
            };
            tips.SetToolTip(monitorVolume,"只调节自己听到的声音，不影响麦克风输入音量。100% 按原始电平播放，建议从低音量逐步调高。");
            EventHandler start=delegate(object sender,EventArgs e) {
                bool keep=sender==returnButton;
                if (hardwareBusy || (keep && (!enabled.Checked || current!=3 || !systemPanel.Visible))) return;
                if (direct) { SetDirect(0); return; }
                if (monitor==null && monitorVolume.Value==0) { notice.Text="请先在麦克风页调高试听音量。"; return; }
                if (!enabled.Checked) {
                    SetDirect(monitorVolume.Value);
                    return;
                }
                if (monitor != null) { StopMonitor(); return; }
                var output=speakers.Current;
                var input=microphones.Current;
                if (input==null || output==null) {
                    notice.Text="请在「耳机」和「麦克风」页分别选择设备。"; return;
                }
                if (!HeadsetEndpoint.SameReceiver(device.HardwareId,output.DevicePath) &&
                    output.Name.Replace(" ","").IndexOf("GSP370",StringComparison.OrdinalIgnoreCase)<0) {
                    notice.Text="请在「耳机」页选择 GSP 370，避免外放啸叫。"; return;
                }
                try {
                    if (keep && (!enabled.Checked || !live.Checked)) {
                        notice.Text="请启用 EQ 和「高级调音」里的实时调音，再开始测试。"; return;
                    }
                    string problem=MicNotice("");
                    if (keep && problem.Length!=0) { notice.Text=problem; return; }
                    listenTimer.Stop();
                    MicPreviewFilter local=null;
                    if (keep) {
                        HeadsetAudio.Listen(output.Id,playDirty ? playback.Read() : null,input.Id,recording.Read(),SelectedNoise,false);
                    } else {
                        local=new MicPreviewFilter(recording.Read(),SelectedNoise);
                    }
                    verifiedNoise=SelectedNoise;
                    systemTest=keep;
                    HeadsetEndpoint.MonitorSession session=null;
                    session=new HeadsetEndpoint.MonitorSession(input.Id,output.Id,keep ? monitorVolume.Value : 0,keep ? 0 : 60000,delegate(string message) {
                        try {
                            BeginInvoke((Action)delegate {
                                if (monitor != session) return;
                                StopMonitor();
                                notice.Text=message;
                            });
                        } catch (InvalidOperationException) { }
                    });
                    quietTicks=0;
                    session.LocalFilter=local;
                    monitor=session;
                    testResult.Text=testGuide;
                    previewStarted=Environment.TickCount;
                    refreshAfterWrite=refreshOnRestore=retriedCapture=false;
                    UpdateMonitorMode();
                    monitorTimer.Start();
                    monitor.Percent=monitorVolume.Value;
                    monitorHint.Text="正在试听 · 仅自己听到 · 剩余 60 秒";
                    notice.Text=keep ? "正在测试系统录音 · 退出诊断即停止。" : localGuide;
                } catch (Exception ex) { notice.Text=ex.Message; }
            };
            monitorButton.Click+=start;
            returnButton.Click+=start;
            speakers.SelectedIndexChanged += delegate { StopMonitor(); };
            microphones.SelectedIndexChanged += delegate { StopMonitor(); };
            FormClosing += delegate(object sender,FormClosingEventArgs args) {
                if (hardwareBusy || direct) {
                    StopMonitor();
                    if (args.CloseReason==CloseReason.UserClosing) {
                        args.Cancel=true;
                        closeAfterStop=true;
                        notice.Text="正在关闭硬件返听，收到确认后自动关闭窗口。";
                    }
                } else StopMonitor();
            };
            Resize += delegate { if (WindowState==FormWindowState.Minimized) StopMonitor(); };
        }

        private void StopMonitor()
        {
            if (direct || hardwareBusy) { SetDirect(0); return; }
            if (monitor == null) return;
            if (!systemTest) listenTimer.Stop();
            MicHold(micCheck,false);
            var session=monitor;
            monitor=null;
            Style(muteReturn,false);
            testResult.Text=testGuide;
            verifiedNoise=-1;
            UpdateMonitorMode();
            monitorTimer.Stop();
            monitorMeter.Text="";
            monitorMeter.ForeColor=Muted;
            session.Dispose();
            notice.Text=systemTest ? "麦克风测试已停止。" : "试听已停止。";
        }
    }
}
