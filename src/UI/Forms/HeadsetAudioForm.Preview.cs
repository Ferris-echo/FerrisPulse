// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 调整时去抖，按住比较仅旁路耳机曲线。对话框关闭时恢复上一次保存的文件。
using System;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public sealed partial class HeadsetAudioForm
    {
        private readonly Timer listenTimer = new Timer { Interval = 140 };
        private ModernCheckBox live;
        private ModernButton compareButton, bassButton;
        private bool bassCheck;
        private bool playDirty, micDirty, comparing;

        private void SetupListening(Control output, Control input, Control basic)
        {
            live = Check(output,"实时试听",true,540,22,112);
            var micLive = Check(input,"实时调音",true,22,389,135);
            tips.SetToolTip(live,"同时控制耳机和麦克风试听。关闭后恢复保存的设置。");
            SetupMonitor(basic);
            compareButton = Command(output,"按住听原声",22,389,124,false);
            tips.SetToolTip(compareButton,"按住鼠标或空格键，暂时移除耳机，保留前级衰减、麦克风和其他音效。");
            bassButton = Command(output,"按住削低频",179,389,131,false);
            tips.SetToolTip(bassButton,"播放有鼓点或贝斯的片段。按住会临时削弱 31–500 Hz，松开恢复，不保存。");
            BindHold(compareButton,false);
            BindHold(bassButton,true);
            Deactivate += delegate { Compare(false); };
            listenTimer.Tick += delegate { Audition(); };
            playback.Edited += delegate { QueueListen(false); };
            recording.Edited += delegate { QueueListen(true); };
            noiseMode.SelectedIndexChanged += delegate { QueueListen(true); };
            micLive.CheckedChanged += delegate { if (live.Checked != micLive.Checked) live.Checked = micLive.Checked; };
            live.CheckedChanged += delegate {
                if (micLive.Checked != live.Checked) micLive.Checked = live.Checked;
                ToggleListening();
            };
            enabled.CheckedChanged += delegate { ToggleListening(); };
            speakers.SelectedIndexChanged += delegate { ResetListening(); };
            microphones.SelectedIndexChanged += delegate { ResetListening(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                listenTimer.Stop();
                try { HeadsetAudio.CancelPreview(); }
                catch (Exception ex) {
                    notice.Text = ex.Message;
                    if (e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
                }
            };
        }

        private void BindHold(ModernButton button,bool bass)
        {
            button.MouseDown += delegate(object sender, MouseEventArgs e) {
                if (e.Button == MouseButtons.Left) Compare(true,bass);
            };
            button.MouseUp += delegate { Compare(false); };
            button.MouseCaptureChanged += delegate { if (!button.Capture) Compare(false); };
            button.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) Compare(true,bass);
            };
            button.KeyUp += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) Compare(false);
            };
            button.LostFocus += delegate { Compare(false); };
        }

        private void QueueListen(bool mic)
        {
            if (mic) micDirty = true; else playDirty = true;
            if (!live.Checked || !enabled.Checked || comparing) return;
            listenTimer.Stop();
            listenTimer.Start();
        }

        private void ResetListening()
        {
            listenTimer.Stop();
            comparing = false;
            Style(compareButton,false); Style(bassButton,false); bassCheck=false;
            try { HeadsetAudio.CancelPreview(); notice.Text = "试听已结束，未保存的调整仍在编辑器中。"; }
            catch (Exception ex) { notice.Text = ex.Message; }
        }

        private void ToggleListening()
        {
            if (!enabled.Checked || !live.Checked) ResetListening();
            else if (playDirty || micDirty) Audition();
        }

        private void Compare(bool down,bool bass=false)
        {
            if (comparing == down) return;
            if (down && !enabled.Checked) { notice.Text = "请先启用 EQ 并保存设置。"; return; }
            comparing = down;
            bassCheck = down && bass;
            Style(compareButton,down && !bass);
            Style(bassButton,bassCheck);
            Audition();
        }

        private void Audition()
        {
            listenTimer.Stop();
            bool play = live.Checked && playDirty, mic = live.Checked && micDirty;
            try
            {
                if (!comparing && !play && !mic)
                {
                    HeadsetAudio.CancelPreview();
                    notice.Text = ConnectionText(false);
                    return;
                }
                AudioCurve curve = play || comparing ? playback.Read() : null;
                if (bassCheck) curve=curve.BassCheck();
                HeadsetAudio.Listen(Selected(speakers),curve,
                    Selected(microphones),mic ? recording.Read() : null,noiseMode.SelectedIndex,comparing && !bassCheck);
                string message = bassCheck ? "已临时削弱低频，松开恢复原曲线。" : comparing ? "原声对比  ·  耳机 已旁路，保留前级衰减" : "正在试听  ·  关闭窗口撤销，保存设置保留";
                notice.Text = mic && !comparing && current==1 ? MicNotice(message) : message;
            }
            catch (Exception ex)
            {
                comparing = false;
                Style(compareButton,false); Style(bassButton,false); bassCheck=false;
                try { HeadsetAudio.CancelPreview(); notice.Text = ex.Message; }
                catch (Exception restore) { notice.Text = restore.Message; }
            }
        }
    }
}
