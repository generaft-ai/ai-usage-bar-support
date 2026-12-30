using System;
using System.IO;
using System.Web.Script.Serialization;
namespace UsageSessions {
 internal static class ClaudeProfileTests {
    static int checks;
    static void Check(bool valid){if(!valid)throw new Exception("Claude profile isolation: "+checks);checks++;}
    static void Main(){
        var codec=new JavaScriptSerializer();
        string home=Path.Combine(Environment.CurrentDirectory,"unregistered"),id;
        string signout=codec.Serialize(new {configDirectory=home,loggedIn=false,authMethod="none"});
        string example=codec.Serialize(new {configDirectory=home,loggedIn=true,authMethod="claude.ai",orgId="example",email="Member@example.invalid"});
        Check(ClaudeProfile.Status(signout,home,false,out id) && id=="");
        Check(!ClaudeProfile.Status(signout,home,true,out id));
        Check(!ClaudeProfile.Status(example,home,false,out id));
        Check(ClaudeProfile.Status(example,home,true,out id) && id=="member@example.invalid\nexample");
        Check(!ClaudeProfile.Status(example,home+"2",true,out id));
        Check(!ClaudeProfile.Status("{}",home,true,out id));
        Check(!ClaudeProfile.Status(example.Replace("claude.ai","api_key"),home,true,out id));
        Check(!ClaudeProfile.Status(example.Replace("Member@example.invalid",""),home,true,out id));
        Check(ClaudeProfile.Setup("Yes, I trust this folder")==0);
        Check(ClaudeProfile.Setup("Do you trust this directory?\n> 1. Yes, I trust this folder\n2. No, exit")==3);
        Check(ClaudeProfile.Setup("Do you trust this directory?\n1. Yes, I trust this folder\n> 2. No, exit")==0);
        Check(ClaudeProfile.Setup("Welcome to Claude Code\nChoose the text style that looks best with your terminal\nDark mode\nLight mode")==1);
        Check(ClaudeProfile.Setup("Claude terms of use. Press Enter to continue")==0);
        Console.WriteLine("Claude sign-in checks: "+checks);
    }
 }
}
