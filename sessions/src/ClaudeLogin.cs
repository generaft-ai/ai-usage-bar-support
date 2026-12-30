using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace UsageSessions
{
    // Explicit button only. The official CLI handles OAuth and its local credentials.
    // Never copy URLs, codes, names, addresses, tokens or diagnostics into the app.
    internal static class ClaudeLogin
    {
        internal static void Run(IWin32Window owner,string exe,string folder)
        {
            if(Directory.EnumerateFileSystemEntries(folder).Any())throw new IOException();
            using(var p=new Process())
            using(var timer=new Timer{Interval=400})
            using(var dialog=new Form{Text="Claude Code にログイン",FormBorderStyle=FormBorderStyle.FixedDialog,
                StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,MaximizeBox=false,MinimizeBox=false,
                ClientSize=new Size(460,145),AutoScaleMode=AutoScaleMode.Dpi,BackColor=Color.White})
            using(var font=new Font("Yu Gothic UI",10))
            {
                dialog.Font=font;
                dialog.Controls.Add(new Label{Text="ブラウザーで Claude の契約アカウントを確認し、ログインしてください。\nこの画面にコードやパスワードを入力する必要はありません。",
                    Left=16,Top=12,Width=428,Height=76,ForeColor=Color.FromArgb(20,44,67)});
                var cancel=new Button{Text="キャンセル",Left=318,Top=95,Width=124,Height=34,DialogResult=DialogResult.Cancel};
                dialog.Controls.Add(cancel);
                dialog.CancelButton=cancel;
                p.StartInfo=new ProcessStartInfo(exe,Allowance.ClaudeArgs+" auth login") {
                    WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                    RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
                };
                p.OutputDataReceived+=delegate{};
                p.ErrorDataReceived+=delegate{};
                if(!p.Start())throw new IOException();
                bool timedOut=false,failed=false;
                try
                {
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    var watch=Stopwatch.StartNew();
                    timer.Tick+=delegate{
                        if(p.HasExited)
                        {
                            failed=p.ExitCode!=0;
                            dialog.DialogResult=DialogResult.OK;
                        }
                        else if(watch.Elapsed.TotalMinutes>=5)
                        {
                            timedOut=true;
                            dialog.DialogResult=DialogResult.Cancel;
                        }
                    };
                    timer.Start();
                    if(Inside.Show(dialog,owner)!=DialogResult.OK && !timedOut)return;
                }
                finally
                {
                    timer.Stop();
                    try{if(!p.HasExited)p.Kill();}catch(Exception){}
                }
                Inside.Say(owner,failed || timedOut?
                    "認証が完了しませんでした。ブラウザーの設定を確認するか、公式 CLI から claude auth login を実行してください。":
                    "ログインしました。「保存して再確認」で利用枠を更新できます。",
                    "Claude Code",MessageBoxButtons.OK,failed || timedOut?MessageBoxIcon.Warning:MessageBoxIcon.Information);
            }
        }
    }
}
