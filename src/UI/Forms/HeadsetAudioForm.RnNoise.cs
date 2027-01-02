// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// Optional download. Only the verified, fixed-destination copy needs elevation.
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public sealed partial class HeadsetAudioForm
    {
        private ModernButton rnButton;
        private bool installingRn;

        private void RefreshRn(bool ready)
        {
            rnButton.Enabled=download==null && !installingRn;
            if (installingRn) return;
            rnButton.Text=rnButton.AccessibleName=ready ? "AI 降噪已安装 ↗" : "下载 AI 降噪";
            tips.SetToolTip(rnButton,ready ? "RNNoise 1.22 已校验 · 点击查看 werman 的开源项目" :
                "从 GitHub 下载 werman 的 RNNoise 1.22，约 14 MB。请先安装 Equalizer APO。");
        }

        private void DownloadRn()
        {
            if (installingRn || download!=null || HardwareCommandBus.IsHardwareSandboxActive) return;
            if (RnNoise.Available()) { Process.Start(RnNoiseInstaller.Project); return; }
            if (!installed) { notice.Text="请先安装 Equalizer APO，再下载 AI 降噪。"; return; }
            if (File.Exists(RnNoise.Destination())) {
                notice.Text="已有同名插件但校验失败，未覆盖。请核对插件版本。";
                return;
            }
            if (MessageBox.Show(this,"从 GitHub 下载 werman 发布的 RNNoise 1.22（约 14 MB），用于降低麦克风背景声。\r\n\r\n校验后会请求管理员权限，只安装单声道插件。不会更改现有音效。安装后在麦克风页选择 AI · RNNoise。\r\n\r\n"+RnNoiseInstaller.Project,
                "下载 AI 降噪",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK || IsDisposed) return;
            var client=new WebClient();
            download=client;
            installingRn=true;
            rnButton.Enabled=setupAction.Enabled=false;
            rnButton.Text="正在下载…";
            notice.Text="正在下载 RNNoise，关闭窗口可取消。";
            client.DownloadProgressChanged+=delegate(object sender,DownloadProgressChangedEventArgs e) {
                if (e.BytesReceived>RnNoiseInstaller.Length) client.CancelAsync();
                if (!IsDisposed && !Disposing) rnButton.Text="下载 "+e.ProgressPercentage+"%";
            };
            client.DownloadDataCompleted+=delegate(object sender,DownloadDataCompletedEventArgs e) {
                try {
                    if (IsDisposed || Disposing || e.Cancelled) return;
                    if (e.Error!=null) { notice.Text="下载失败，请检查 GitHub 连接后重试。"; return; }
                    byte[] bytes=RnNoiseInstaller.Extract(e.Result);
                    Guid token=Guid.NewGuid();
                    string path=RnNoiseInstaller.Staging(token);
                    RnNoiseInstaller.WriteNew(path,bytes);
                    try {
                        rnButton.Text="正在安装…";
                        var info=new ProcessStartInfo(Application.ExecutablePath,RnNoiseInstaller.Switch+" "+token.ToString("N")) {
                            UseShellExecute=true, Verb="runas", WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory
                        };
                        using (var helper=Process.Start(info)) {
                            helper.WaitForExit();
                            notice.Text=helper.ExitCode==0 && RnNoise.Available() ?
                                "AI 降噪已安装。请在麦克风页选择 AI · RNNoise。" :
                                "未安装，请检查管理员权限与 Equalizer APO 插件目录。";
                        }
                    } finally { try { File.Delete(path); } catch (IOException) { } }
                } catch (System.ComponentModel.Win32Exception ex) {
                    notice.Text=ex.NativeErrorCode==1223 ? "已取消安装 AI 降噪。" : ex.Message;
                } catch (Exception ex) { notice.Text=ex.Message; }
                finally {
                    installingRn=false;
                    download=null;
                    client.Dispose();
                    if (!IsDisposed && !Disposing) UpdateConnection();
                }
            };
            try {
                if (ServicePointManager.SecurityProtocol!=0) ServicePointManager.SecurityProtocol|=(SecurityProtocolType)3072;
                client.Headers[HttpRequestHeader.UserAgent]="FerrisPulse-GSP370";
                client.DownloadDataAsync(new Uri(RnNoiseInstaller.Url));
            } catch {
                installingRn=false;
                download=null;
                client.Dispose();
                UpdateConnection();
                throw;
            }
        }
    }
}
