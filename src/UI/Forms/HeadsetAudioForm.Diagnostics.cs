// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 检测与安装、接入分离。只在用户点击时查询接收器，不启动录音或写入配置。
using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public sealed partial class HeadsetAudioForm
    {
        private ModernButton selector, diagnose, copyReport;
        private Label versionLabel, checkSummary;
        private string status, receiverTime;
        private bool installed, linked;
        private readonly string[] checks = { "接收器", "耳机播放", "麦克风", "输入音量", "音效组件", "主配置", "设备规则", "均衡器", "其他音效" };
        private readonly Label[] results=new Label[9], advice=new Label[9];
        private readonly int[] severity=new int[9];
        private const int Good=0, Skip=1, Warn=2, ErrorLevel=3;

        private void BuildDiagnostics(Control page)
        {
            Title(page,"设备诊断",18);
            checkSummary=Caption(page,"",145,15,265,32);
            checkSummary.BringToFront();
            var micTest=Command(page,"麦克风测试",411,14,126,false);
            micTest.BringToFront();
            micTest.Click+=delegate {
                setupPanel.Visible=false;
                systemPanel.Visible=true;
                systemPanel.BringToFront();
                testResult.Text=enabled.Checked ? testGuide : "请先勾选「启用 EQ」再开始测试。";
                UpdateMonitorMode();
            };
            diagnose=Command(page,"一键检测",547,14,115,true);
            diagnose.Click+=delegate { RunChecks(); };
            Put(page,new Panel {BackColor=Line},22,58,640,1);
            for (int i=0;i<checks.Length;i++) {
                int y=64+33*i;
                Caption(page,checks[i],22,y,98,31).ForeColor=Ink;
                results[i]=Caption(page,"",127,y,146,31);
                advice[i]=Caption(page,"",278,y,384,31);
            }
            Put(page,new Panel {BackColor=Line},22,365,640,1);
            Row(0,Skip,"待检测","点击「一键检测」读取实时电量和连接状态");
            copyReport=Command(page,"复制检测结果",467,376,195,false);
            copyReport.Click+=delegate {
                string text=checkSummary.Text;
                for (int i=0;i<checks.Length;i++)
                    text+="\r\n"+checks[i]+"  ·  "+results[i].Text+"  "+advice[i].Text;
                try { Clipboard.SetText(text); notice.Text="已复制检测结果"; }
                catch (System.Runtime.InteropServices.ExternalException) { notice.Text="剪贴板被占用，请稍后重试"; }
            };
        }

        private void Row(int i,int level,string result,string detail)
        {
            severity[i]=level;
            results[i].Text=result;
            results[i].ForeColor=level==Good ? Accent : level==Skip ? Muted :
                level==Warn ? Color.FromArgb(255,193,96) : Color.FromArgb(255,128,128);
            advice[i].Text=detail;
            tips.SetToolTip(advice[i],detail);
            tips.SetToolTip(results[i],result+"  ·  "+detail);
        }

        private void RunChecks()
        {
            if (!diagnose.Enabled) return;
            diagnose.Enabled=copyReport.Enabled=false;
            diagnose.Text="检测中…";
            Row(0,Skip,"正在查询","只读取电量，不改变耳机设置");
            UpdateConnection();
            ThreadPool.QueueUserWorkItem(delegate {
                int code;
                try { code=HardwareCommandBus.ProbeHeadsetBattery(device); }
                catch (UnauthorizedAccessException) { code=-6; }
                catch (TimeoutException) { code=-1; }
                catch (Exception) { code=-7; }
                try {
                    BeginInvoke((Action)delegate {
                        if (IsDisposed || Disposing) return;
                        diagnose.Enabled=copyReport.Enabled=true;
                        diagnose.Text="一键检测";
                        receiverTime=DateTime.Now.ToString("HH:mm");
                        ShowReceiver(code);
                        UpdateConnection();
                        if (current==3 && download==null) notice.Text=ConnectionText(false);
                    });
                } catch (InvalidOperationException) { }
            });
        }

        private void ShowReceiver(int code)
        {
            if (code>=0) Row(0,Good,"已连接  ·  "+code+"%","接收器有响应，充电状态仅能估算");
            else if (code==-2) Row(0,ErrorLevel,"耳机未连接","请打开或唤醒耳机，靠近接收器后重试");
            else if (code==-3) Row(0,ErrorLevel,"接收器未找到","重插接收器，刷新设备后重新打开音效页");
            else if (code==-4) Row(0,Skip,"未查询","测试模式或当前驱动不支持直接查询");
            else if (code==-5) Row(0,ErrorLevel,"串口未就绪","请检查设备管理器中的 USB 串行设备");
            else if (code==-6) Row(0,ErrorLevel,"串口占用或拒绝访问","退出其他耳机管理程序后重试");
            else Row(0,ErrorLevel,"接收器无响应","请重插无线接收器，等待几秒再检测");
        }

        private void CheckEndpoint(int i,EndpointMenu menu,bool capture)
        {
            var ep=menu.Current;
            if (menu.LostSelection) { Row(i,ErrorLevel,"原设备已断开","重新打开音效页，选择当前设备并保存"); return; }
            if (ep==null) { Row(i,Skip,"未选择","若需处理此端，请在对应页面选择设备"); return; }
            string state=ApoDiagnostics.ReadBinding(ep.Id,capture,true);
            if (state=="已绑定" || state=="Voice Clarity") {
                int hr=HeadsetEndpoint.MonitorSession.CheckFormat(ep.Id,capture);
                if (hr!=0) {
                    Row(i,ErrorLevel,hr.ToString("X8"),hr==unchecked((int)0x80040154)
                        ? "音频组件未注册，请恢复原有效果包或修复驱动" : "无法读取音频格式，请检查设备和驱动");
                    return;
                }
            }
            if (state=="设备离线") Row(i,ErrorLevel,state,"重连后重新打开音效页，选择设备并保存");
            else if (state=="音频增强已关闭") Row(i,ErrorLevel,"增强已关闭","在 Windows 声音设置中打开此设备的音频增强");
            else if (capture && failedReading!=null && failedMic==ep.Id) Row(i,ErrorLevel,"未测到衰减",failedReading+" · 系统 EQ 待排查");
            else if (state=="Voice Clarity") Row(i,Warn,"系统音效","Voice Clarity 可能绕过 EQ，建议保留并实测衰减");
            else if (state=="组件缺失") Row(i,ErrorLevel,state,"修复 Equalizer APO 后重新绑定");
            else if (state=="未绑定" || state=="未检测到绑定")
                Row(i,Warn,state,installed ? "在「选择设备」中勾选"+(capture ? "录音" : "播放")+"设备，按提示重启" : "需要 EQ 时请先安装 Equalizer APO");
            else if (state!="已绑定") Row(i,ErrorLevel,state,"请检查设备属性和读取权限");
            else if (Gsp370Driver.IsReceiver(device.HardwareId) && !HeadsetEndpoint.SameReceiver(device.HardwareId,ep.DevicePath))
                Row(i,Warn,"请核对设备","已绑定，但无法确认来自同一接收器  ·  "+ep.Name);
            else Row(i,Good,state,ep.Name+"  ·  音频增强可用");
        }

        private void CheckVolume()
        {
            if (microphones.Current==null) { Row(3,Skip,"未检测","未选择录音设备"); return; }
            try {
                if (microphone!=null) {
                    int levelNow=microphone.Level;
                    if (microphone.Muted || levelNow==0) Row(3,ErrorLevel,microphone.Muted ? "已静音" : "音量为零","在麦克风页取消静音或提高音量并应用");
                    else if (failedReading!=null && failedMic==Selected(microphones)) Row(3,Good,levelNow+"%","试听可比较音色，通话效果未验证");
                    else Row(3,Good,levelNow+"%","点击上方「麦克风测试」检查系统录音");
                    return;
                }
            } catch (Exception) { }
            Row(3,Warn,"无法读取","请检查录音设备连接与权限，重新打开音效页");
        }

        private void CheckFiles(string dir)
        {
            string main=Path.Combine(dir,"config.txt"), owned=Path.Combine(dir,HeadsetAudio.FileName);
            installed=File.Exists(main);
            linked=false;
            bool haveSelector=false;
            bool rn=RnNoise.Available();
            RefreshRn(rn);
            try {
                SelectorStartInfo(ApoInstallPath());
                haveSelector=true;
                if (SelectedNoise==RnNoise.Mode && !rn)
                    Row(4,ErrorLevel,"插件不可用","请核对 RNNoise 版本和安装路径，或关闭降噪");
                else Row(4,Good,"选择器就绪",rn ? "Equalizer APO · RNNoise 1.22 已校验" : "Equalizer APO · 设备选择器文件齐全");
            } catch (Exception ex) {
                Row(4,installed ? ErrorLevel : Warn,installed ? "选择器异常" : "未检测到组件",
                    installed ? (ex.Message.Contains("qwindows") ? "缺少 Qt 平台插件，请修复 Equalizer APO" : "缺少设备选择器，请修复 Equalizer APO") : "仅 EQ 需要安装，电量和耳机返听不受影响");
            }
            selector.Enabled=haveSelector;
            if (!installed) {
                Row(5,Warn,"缺少主配置",haveSelector ? "请修复安装或检查配置目录" : "安装后勾选所需设备，按提示重启");
                Row(6,Skip,"未检测","接入后检测设备编号");
                Row(8,Skip,"未检测","需要可读取的主配置");
                return;
            }
            try {
                var lines=File.ReadAllLines(main);
                int includes=ApoDiagnostics.IncludeCount(lines);
                linked=includes==1;
                if (includes>1) Row(5,ErrorLevel,"重复引用","请在配置编辑器中只保留一次音效引用");
                else if (linked) Row(5,Good,"已接入","主配置已引用一次音效文件");
                else if (String.Join("\n",lines).IndexOf(HeadsetAudio.FileName,StringComparison.OrdinalIgnoreCase)>=0)
                    Row(5,ErrorLevel,"引用异常","检查引用是否被注释，或使用了不同的路径");
                else Row(5,Warn,"未接入","点击「备份并接入」，保留原有音效");
                string extra=ApoDiagnostics.ExtraEffects(lines);
                if (extra=="") Row(8,Good,"未发现叠加","仅检查主配置中的常用音效指令");
                else {
                    Row(8,Warn,"可能叠加",extra.Replace("example.txt","已加载示例音效").Replace(" + "," · "));
                    tips.SetToolTip(advice[8],extra+"。额外音效可能改变音量或音色，程序会保留它们。");
                }
            } catch (Exception) {
                Row(5,ErrorLevel,"读取失败","请检查 config.txt 的读取权限");
                Row(8,Skip,"未检测","主配置不可读");
            }
            try {
                if (!File.Exists(owned)) { Row(6,Warn,"尚未生成","启用 EQ 并保存设置后再检测"); return; }
                string state=ApoDiagnostics.CurveState(File.ReadAllLines(owned),Selected(speakers),Selected(microphones));
                if (state=="已匹配") Row(6,Good,state,"所选设备编号与音效文件一致");
                else if (state=="来源不明") Row(6,ErrorLevel,state,"同名文件已有其他内容，请先备份并检查");
                else if (state=="已旁路") Row(6,enabled.Checked ? Warn : Skip,state,"启用 EQ 后点击「保存设置」写入曲线");
                else Row(6,ErrorLevel,state,"重新选择设备并保存，换 USB 口后编号可能改变");
            } catch (Exception) { Row(6,ErrorLevel,"读取失败","请检查音效配置文件的读取权限"); }
        }

        private void UpdateConnection()
        {
            CheckEndpoint(1,speakers,false);
            CheckEndpoint(2,microphones,true);
            CheckVolume();
            CheckFiles(HeadsetAudio.ConfigDirectory);
            if (!enabled.Checked) Row(7,Skip,"已关闭","勾选「启用 EQ」并保存后才会应用音效");
            else if (speakers.Current==null && microphones.Current==null) Row(7,Warn,"未选设备","请至少选择一个播放或录音设备");
            else if ((speakers.Current!=null && severity[1]>=Warn) || (microphones.Current!=null && severity[2]>=Warn))
                Row(7,Skip,"待验证","请查看上方的播放与录音设备提示");
            else if (!linked || severity[6]!=Good) Row(7,Skip,"等待配置","请先完成主配置接入和设备匹配");
            else if (!String.IsNullOrWhiteSpace(HeadsetAudio.LastError)) Row(7,ErrorLevel,"上次应用失败",HeadsetAudio.LastError);
            else if (playDirty || micDirty) Row(7,Warn,"有未保存调整","点击「保存设置」保留调整，关闭会撤销试听");
            else Row(7,Good,"已启用","耳机按住听原声，麦克风请用上方测试实测");

            selector.Visible=installed;
            versionLabel.Visible=!installed;
            setupAction.Visible=!linked;
            copyReport.Visible=linked;
            if (download==null) {
                setupAction.Text=setupAction.AccessibleName=installed ? "备份并接入" : "安装 Equalizer APO";
                setupAction.Enabled=!installed || severity[5]!=ErrorLevel;
                tips.SetToolTip(setupAction,installed ? HeadsetAudio.ConfigDirectory : "从 SourceForge 下载并校验官方安装包");
            }
            navigation[3].Text="诊断";
            int errors=0,warnings=0,first=-1;
            for (int i=0;i<checks.Length;i++) {
                if (severity[i]==ErrorLevel) errors++;
                if (severity[i]==Warn) warnings++;
                if (severity[i]>=Warn && (first<0 || severity[i]>severity[first])) first=i;
            }
            checkSummary.Text=!diagnose.Enabled ? "正在检查设备与配置…" :
                (errors>0 ? errors+" 项异常  ·  "+warnings+" 项提醒" :
                    warnings>0 ? "无异常  ·  "+warnings+" 项提醒" : "已检查项正常")+
                (severity[0]==Skip ? "  ·  未查连接" : "  ·  连接检测 "+receiverTime);
            status=first>=0 && first!=8 ? checks[first]+" · "+results[first].Text :
                !enabled.Checked ? "EQ 已关闭" : "绑定与配置匹配，实际音效待试听";
            tips.SetToolTip(navigation[3],checkSummary.Text);
        }
    }
}
