using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Cog;

public enum SessionAction { New, Resume, Fork }
public sealed record LaunchOptions(SessionAction Action=SessionAction.New, string SessionId="", bool Last=false,
    string Sandbox="", string Approval="", HostMode Host=HostMode.Automatic, bool Bypass=false, bool AutomaticReview=false,
    bool NoDaemon=false);
public sealed record LaunchPlan(ProcessStartInfo Start, string[] Arguments, string Explanation, bool Sensitive)
{
    public ScopedEnvironment? Environment {get;init;}
    internal string? NodeBin {get;init;}
    private Settings? Selection {get;init;}
    private HostMode Host {get;init;}
    // A launch plan can sit in a dialog for an arbitrary amount of time. Check
    // the approved program, interpreter and terminal again without silently
    // substituting a new command, or depending on unrelated installed tools.
    public void RecheckPrograms()
    {
        var verified=LauncherIdentity.CheckedSelection(Selection??throw new InvalidOperationException(),Environment);
        var current=Processes.Invocation(verified,true,Host,out var node,Arguments);
        if(!Discovery.Paths.Equals(current.FileName,Start.FileName) || !Discovery.Paths.Equals(NodeBin,node) ||
            !current.ArgumentList.SequenceEqual(Start.ArgumentList) || current.Arguments!=Start.Arguments)
            throw new InvalidOperationException("The selected terminal or runtime changed. Review the launch command again.");
    }
    public string CopyCommand => Processes.Preview(Start,Environment,NodeBin);
    public LaunchPlan WithEnvironment(ScopedEnvironment scope)
    {
        if(NodeBin!=null)Start.Environment["PATH"]=Start.Environment["PATH"]![(NodeBin.Length+1)..];
        scope.Apply(Start);
        if(NodeBin!=null)Processes.PinNode(Start,NodeBin);
        return this with {Environment=scope,Explanation=Explanation+"\n\nSelected development tools   "+
            string.Join(", ",scope.Tools.Select(r=>r.Name+" "+r.Version))};
    }
    public static bool Identifier(string value,bool model=false) =>
        value.Length is > 0 and <= 128 && !value.Contains("..") &&
        !Regex.IsMatch(value,@"(?i)^(sk-|gh[pousr]_|github_pat_|eyJ[A-Za-z0-9]{12})") &&
        Regex.IsMatch(value, model ? @"\A[a-zA-Z0-9][a-zA-Z0-9._:/-]*\z" : @"\A[a-zA-Z0-9][a-zA-Z0-9._-]*\z");
    public static bool CanLaunch(Installation? cli,string directory) =>
        cli?.Eligible==true && Discovery.ValidFile(cli.Path) && Path.IsPathFullyQualified(directory) && Directory.Exists(directory);
    public static string ExplainSandbox(string value) => value switch {
        "read-only"=>"Read-only requests no file writes inside the sandbox.",
        "workspace-write"=>"Workspace write allows edits in the workspace and other permitted roots. Network and other paths remain subject to Codex policy.",
        "danger-full-access"=>"Full access removes the Codex filesystem sandbox. Commands have the rights of your Windows account.",
        _=>"Codex chooses the sandbox from its effective configuration or saved session." };
    public static string ExplainApproval(string value) => value switch {
        "on-request"=>"Codex decides when to ask for your approval.",
        "never"=>"Codex will never ask for approval. Denied actions can fail.",
        "untrusted"=>"Codex can run trusted commands without asking. Other commands need approval.",
        "on-failure"=>"Legacy policy requests approval after a sandbox failure.",
        _=>"Codex keeps its configured or saved approval policy." };
    public static LaunchOptions Defaults(CapabilitySet set) => new(
        Sandbox:set.Sandboxes.Contains("workspace-write") ? "workspace-write" : "",
        Approval:set.Approvals.Contains("on-request") ? "on-request" : "");

    public static LaunchPlan Create(Settings s,CapabilitySet set,LaunchOptions options)
    {
        s.Validate();
        if(!Discovery.Paths.Equals(s.CodexPath,set.Path)) throw new InvalidOperationException("Recheck this Codex installation before launch.");
        var args=new List<string>();
        string command=options.Action switch {SessionAction.Resume=>"resume",SessionAction.Fork=>"fork",SessionAction.New=>"",_=>throw new ArgumentException()};
        void Require(bool ok,string field)
        {
            if(!ok) throw new InvalidOperationException(field+" is unavailable for this command. Clear it or refresh compatibility.");
        }
        bool Supports(string flag)=>set.Option(flag) && (command.Length==0 || set.Has(command+" "+flag));
        void Option(string flag,string? value=null)
        {
            Require(Supports(flag),flag);
            args.Add(flag); if(value!=null) args.Add(value);
        }
        if(command!="")
        {
            Require(set.Has(command),command); args.Add(command);
            if(options.Last) { Require(set.Has(command+" --last"),"--last"); args.Add("--last"); }
            if(options.SessionId.Length>0) Require(!options.Last && set.Has(command+" id") && Guid.TryParseExact(options.SessionId,"D",out _),"Session ID");
        }
        else Require(!options.Last && options.SessionId.Length==0,"Session selector");
        if(options.Bypass || options.AutomaticReview)
        {
            Require(options.Sandbox=="" && options.Approval=="" && !(options.Bypass && options.AutomaticReview) && !s.UseMxcSandbox,"Conflicting access choices");
            Option(options.Bypass ? "--dangerously-bypass-approvals-and-sandbox" : "--approve-for-me");
        }
        else
        {
            if(options.Sandbox.Length!=0)
            {
                Require(set.Sandboxes.Contains(options.Sandbox),"Sandbox");
                Option("--sandbox",options.Sandbox);
            }
            if(options.Approval.Length!=0)
            {
                Require(set.Approvals.Contains(options.Approval),"Approval policy");
                Option("--ask-for-approval",options.Approval);
            }
        }
        // Resume and fork preserve the thread's saved working roots. The process
        // directory still scopes the picker. --cd is for a new session only.
        if (command=="" && Supports("--cd")) Option("--cd",s.WorkingDirectory);
        if(s.NoAlternateScreen) Option("--no-alt-screen");
        if(options.NoDaemon) Option("--no-daemon");
        if(s.Model.Length!=0) Option("--model",s.Model);
        if(s.CodexProfile.Length!=0) Option("--profile",s.CodexProfile);
        if(s.Reasoning.Length!=0)
        {
            Require(set.Has("reasoning") && set.Models.Any(m=>m.Name==s.Model && m.Efforts.Contains(s.Reasoning)),"Reasoning for this model");
            Option("--config","model_reasoning_effort="+s.Reasoning);
        }
        if(s.UseMxcSandbox)
        {
            Require(set.Has("sandbox probe") && options.Sandbox=="workspace-write","Verified Windows workspace sandbox");
            Option("--config","windows.sandbox=mxc");
        }
        if(options.SessionId.Length!=0) args.Add(options.SessionId);
        string explanation=options.Bypass ? "Bypass all Codex sandbox and approval checks. Use only in an externally isolated environment." :
            options.AutomaticReview ? "Codex uses workspace write with automatic review of approval requests for this conversation." :
            ExplainSandbox(options.Sandbox)+" "+ExplainApproval(options.Approval);
        return new(Processes.Invocation(s,true,options.Host,out var nodeBin,[..args]),[..args],explanation,
            options.Bypass || options.AutomaticReview || options.Sandbox=="danger-full-access" || options.Approval=="never")
            {NodeBin=nodeBin,Selection=s.Snapshot(),Host=options.Host};
    }
}
