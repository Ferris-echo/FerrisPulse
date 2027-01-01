// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 就地解释术语，不抢占设置控件的点击区域。
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public sealed partial class HeadsetAudioForm
    {
        private sealed class HelpBadge : Control
        {
            private bool over;
            internal HelpBadge()
            {
                DoubleBuffered = true;
                Cursor = Cursors.Help;
                AccessibleRole = AccessibleRole.HelpBalloon;
                TabStop = true;
            }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); over=true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over=false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                Color color = over || Focused ? Accent : Muted;
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float side = Math.Min(Width,Height);
                using (var pen = new Pen(color,Math.Max(1f,side/20f)))
                    g.DrawEllipse(pen,side*.13f,side*.13f,side*.74f,side*.74f);
                using (var font = new Font("Segoe UI",side*.59f,FontStyle.Bold,GraphicsUnit.Pixel))
                    TextRenderer.DrawText(g,"?",font,ClientRectangle,color,TextFormatFlags.HorizontalCenter |
                        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            }
        }

        private void HelpAt(Control host, int x, int y, string name, string explanation)
        {
            foreach (Control item in host.Controls)
                if ((item is Label || item is ModernCheckBox) && item.Left < x &&
                    item.Bounds.IntersectsWith(new Rectangle(x,y,20,20)))
                    item.Width = x - item.Left;
            var badge = Put(host,new HelpBadge { BackColor=host == this ? Canvas : Surface,
                AccessibleName=name + "说明", AccessibleDescription=explanation },x,y,20,20);
            badge.BringToFront();
            string message = name + "\r\n" + explanation;
            tips.SetToolTip(badge,message);
            badge.GotFocus += delegate { badge.Invalidate(); tips.Show(message,badge,0,badge.Height+3,12000); };
            badge.LostFocus += delegate { tips.Hide(badge); badge.Invalidate(); };
            badge.Click += delegate { tips.Show(message,badge,0,badge.Height+3,12000); };
        }

        private void AddHelp(Control output, Control input, Control controls, Control games, Control setup)
        {
            tips.AutoPopDelay = 12000;
            HelpAt(this,681,69,"启用 EQ","均衡器可以分别调节低音、中音和高音。\r\n取消勾选并保存，会停用 的耳机和麦克风曲线。");
            foreach (var page in new Control[] { output,input })
            {
                HelpAt(page,87,349,"前级增益","先把整段声音一起调大或调小，单位是分贝（dB）。\r\n0 表示不变，负数会降低音量。建议从 0 开始。");
                HelpAt(page,345,349,"自动预留余量","提升某些频段可能造成破音。打开后会按提升幅度自动降低前级。\r\n例如最高提升 3 dB、没有其他滤波器时，前级最多为 −3 dB。建议开启。");
                HelpAt(page,644,349,"实际前级","这是计入自动余量后，将使用的增益。\r\n它可能低于你填的数值，不含系统音量或其他音效的增益。");
                HelpAt(page,509,396,"高级滤波器","可以只调一小段频率。Fc 是中心或截止频率，Gain 是增益，Q 控制范围。\r\n与上方十段曲线叠加。日常听歌只调曲线即可。");
            }
            HelpAt(controls,87,278,"声音风格","自然保留原声，清晰突出咬字，低沉增加厚度、减轻齿音。\r\n进入高级调音可以编辑和保存两组自定义曲线。");
            foreach (var host in new Control[] {input,controls})
                HelpAt(host,405,host==input ? 27 : 278,"麦克风降噪","弱保留更多原声，中适合日常通话，强更明显地削弱低频轰鸣和高频嘶声。\r\n只削弱特定频段，可能改变人声，无法分离键盘声或旁人说话。");
            string liveHint="拖动曲线或点击预设，稍停后就能试听。耳机和麦克风共用此选项。\r\n关闭试听会撤销临时音效，点击「保存设置」才会保留。";
            HelpAt(output,620,27,"实时试听",liveHint);
            HelpAt(input,98,396,"实时调音",liveHint);
            HelpAt(controls,104,357,"听见自己","把所选麦克风的声音送到耳机，方便边说边调。请戴上耳机再开启。\r\n只在本机播放，可能有少量延迟。切换页面或满 60 秒自动停止。");
            HelpAt(output,149,396,"原声对比","按住时移除耳机曲线和高级滤波器，松开恢复。\r\n保留前级衰减和其他音效，不改变麦克风。");
            HelpAt(controls,87,93,"输入音量","决定麦克风送到电脑的音量。点「应用音量」后生效。\r\n如果别人听你说话太轻，可以稍微调高。");
            HelpAt(controls,241,123,"输入电平","显示此刻麦克风收到的声音强度。试着说话观察变化。\r\n如果经常顶到最右端，建议降低输入音量，减少破音。");
            if (restore != null) {
                HelpAt(controls,87,182,"耳机返听","把自己的说话声送回耳机，减少戴耳机时不自觉地大声说话。\r\n建议从 10% 试起，0% 关闭。只影响你自己听到的声音。");
                HelpAt(controls,449,182,"重连时恢复","勾选并应用耳机返听后，耳机重新连接时会再次发送上次的数值。\r\nGSP 370 无法读回当前耳机返听，界面显示的是上次设置。");
            }
            HelpAt(games,166,25,"按应用切换耳机 EQ","检测到指定程序时自动切换耳机曲线。靠前的规则优先。\r\n程序退出后恢复原曲线，试听期间暂停自动切换。");
            HelpAt(setup,107,23,"一键检测","查询接收器电量，检查设备、输入音量和 Equalizer APO 配置，不会录音或修改设置。\r\n检测无法确认实际听感。请用麦克风试听，耳机返听不会经过电脑 EQ。");
        }
    }
}
