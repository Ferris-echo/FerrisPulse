// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 试听默认关闭，仅用户点击后打开，离开麦克风页面即停。
using System;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public sealed partial class HeadsetAudioForm
    {
        private HeadsetEndpoint.MonitorSession monitor;
        private ModernButton monitorButton;
        private TactileSmoothSliderControl monitorVolume;
        private readonly Timer monitorTimer = new Timer { Interval = 120 };
        private Label monitorMeter;

        private void SetupMonitor(Control page)
        {
            Caption(page,"麦克风试听",22,350,104,34).ForeColor=Ink;
            Caption(page,"戴上耳机，从低音量开始。100% 为原始电平，60 秒后停止。",142,389,518,26);
            monitorButton = Command(page,"开始试听",538,350,124,false);
            monitorVolume = Put(page,new TactileSmoothSliderControl(),142,350,215,34);
            monitorVolume.Value=20;
            monitorVolume.AccessibleName="试听音量";
            var levelText = Caption(page,"20%",365,350,54,34);
            monitorMeter = Caption(page,"已关闭",432,350,92,34);
            tips.SetToolTip(monitorMeter,"收到的麦克风峰值，单位 dBFS。越接近 0，信号越强。该读数不含试听音量。");
            monitorTimer.Tick += delegate {
                if (monitor == null) return;
                int peak=monitor.Meter;
                monitorMeter.Text = peak==0 ? "无信号" : Math.Round(20*Math.Log10(peak/32768.0))+" dBFS";
                monitorMeter.ForeColor = peak>30000 ? System.Drawing.Color.Orange : peak<600 ? Muted : Accent;
            };
            monitorVolume.ValueChanged += delegate {
                levelText.Text = monitorVolume.Value + "%";
                if (monitor != null) monitor.Percent=monitorVolume.Value;
            };
            tips.SetToolTip(monitorVolume,"只调节自己听到的声音，不影响麦克风输入音量。100% 按原始电平播放，建议从低音量逐步调高。");
            monitorButton.Click += delegate {
                if (monitor != null) { StopMonitor(); return; }
                var output=speakers.Current;
                var input=microphones.Current;
                if (input==null || output==null) {
                    notice.Text="请先在耳机 和麦克风 页各选择一个设备。"; return;
                }
                if (!HeadsetEndpoint.SameReceiver(device.HardwareId,output.DevicePath) &&
                    output.Name.Replace(" ","").IndexOf("GSP370",StringComparison.OrdinalIgnoreCase)<0) {
                    notice.Text="请先在耳机 页选择 GSP 370，避免外放啸叫。"; return;
                }
                try {
                    HeadsetEndpoint.MonitorSession session=null;
                    session=new HeadsetEndpoint.MonitorSession(input.Id,output.Id,monitorVolume.Value,60000,delegate(string message) {
                        try {
                            BeginInvoke((Action)delegate {
                                if (monitor != session) return;
                                StopMonitor();
                                notice.Text=message;
                            });
                        } catch (InvalidOperationException) { }
                    });
                    monitor=session;
                    monitorTimer.Start();
                    monitor.Percent=monitorVolume.Value;
                    monitorButton.Text="停止试听";
                    Style(monitorButton,true);
                    notice.Text=MicNotice("麦克风 → "+output.Name+"  ·  60 秒后自动停止");
                } catch (Exception ex) { notice.Text=ex.Message; }
            };
            speakers.SelectedIndexChanged += delegate { StopMonitor(); };
            microphones.SelectedIndexChanged += delegate { StopMonitor(); };
            FormClosing += delegate { StopMonitor(); };
            Resize += delegate { if (WindowState==FormWindowState.Minimized) StopMonitor(); };
        }

        private void StopMonitor()
        {
            if (monitor == null) return;
            var session=monitor;
            monitor=null;
            monitorTimer.Stop();
            monitorMeter.Text="已关闭";
            monitorMeter.ForeColor=Muted;
            session.Dispose();
            monitorButton.Text="开始试听";
            Style(monitorButton,false);
            notice.Text="试听已关闭。";
        }
    }
}
