using Cog;

internal static class HostTests
{
    internal static async Task Run(string root,Settings current,Action<string,bool> check)
    {
        var project=Directory.CreateDirectory(Path.Combine(root,"Test O’Brien & München 100%!")).FullName;
        var s=current.Snapshot();
        s.WorkingDirectory=project;
        s.CodexPath=Path.Combine(project,"host.cmd");
        File.WriteAllText(s.CodexPath,"""
            @echo off
            if "%~1" NEQ "%COG_TEST_FOLDER%" exit /b 31
            if "%CD%" NEQ "%COG_TEST_FOLDER%" exit /b 32
            if "%CODEX_HOME%" NEQ "%COG_TEST_HOME%" exit /b 33
            if "%COG_TEST_INHERIT%" NEQ "inherited" exit /b 34
            if defined CODEX_API_KEY exit /b 35
            if not defined COG_TEST_RESULT exit /b 36
            echo ok>"%COG_TEST_RESULT%"
            exit /b 0
            """.ReplaceLineEndings("\r\n"));
        Environment.SetEnvironmentVariable("COG_TEST_INHERIT","inherited");
        string? term=Environment.GetEnvironmentVariable("TERM");
        try
        {
            Environment.SetEnvironmentVariable("TERM","dumb");
            var terminal=Processes.Invocation(s,true,HostMode.Automatic);
            check("New console ignores a non-interactive parent TERM and previews the child-only change",
                !terminal.Environment.ContainsKey("TERM") && Processes.Preview(terminal).Contains("Remove('TERM')") &&
                Processes.Invocation(s,false,HostMode.Automatic).Environment["TERM"]=="dumb" && Environment.GetEnvironmentVariable("TERM")=="dumb");
            Environment.SetEnvironmentVariable("TERM","xterm-256color");
            check("An interactive parent TERM is retained",Processes.Invocation(s,true,HostMode.Automatic).Environment["TERM"]=="xterm-256color");
        }
        finally{Environment.SetEnvironmentVariable("TERM",term);}
        foreach(var mode in Enum.GetValues<HostMode>())
        {
            if(mode==HostMode.WindowsTerminal && Discovery.TerminalPath()==null)continue;
            var marker=Path.Combine(root,mode+".result");
            var run=Processes.Invocation(s,mode==HostMode.WindowsTerminal,mode,project);
            run.Environment["COG_TEST_RESULT"]=marker;
            run.Environment["COG_TEST_HOME"]=s.CodexHome;
            run.Environment["COG_TEST_FOLDER"]=project;
            int exit;
            if(mode==HostMode.WindowsTerminal)
            {
                using var terminal=System.Diagnostics.Process.Start(run)!;
                for(int i=0;i<60 && !File.Exists(marker);i++)await Task.Delay(100);
                exit=terminal.HasExited?terminal.ExitCode:0;
            }
            else exit=(await Processes.Run(run,12)).ExitCode;
            check(mode+" passes the folder, individual arguments and inherited environment to a disposable script",exit==0 && File.Exists(marker) && File.ReadAllText(marker).Trim()=="ok");
        }
        foreach(var mode in new[]{HostMode.Automatic,HostMode.CommandPrompt,HostMode.PowerShell})
        {
            var info=Processes.Invocation(current,false,mode,"--version");
            check("Real npm version probe through "+mode,CapabilityEngine.VersionOf(await Processes.Run(info,8))!=null);
        }
        string data="Windows ’ ‘ ‚ ‛ ' $\u0060 ("+Guid.NewGuid().ToString("N")+")";
        var safe=Processes.StartInfo(s.PowerShellPath,"-NoLogo","-NoProfile","-Command",
            "if("+Processes.QuotePs(data)+" -ceq $env:COG_EXPECTED){exit 42};exit 1");
        safe.Environment["COG_EXPECTED"]=data;
        check("PowerShell treats smart quotes and interpolations as data",(await Processes.Run(safe,6)).ExitCode==42);
        var standalone=Discovery.Classify(Environment.ProcessPath!,"fixture")!;
        check("Native executable and unrelated program distinguished",standalone.Channel==Distribution.Native &&
            !(await Discovery.Verify(Discovery.Classify(Path.Combine(Environment.SystemDirectory,"where.exe"),"fixture")!,s,default)).Install.Eligible);
    }
}
