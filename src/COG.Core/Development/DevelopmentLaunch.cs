namespace Cog;

// A project binding affects the launcher and its session picker. Installation,
// account and recovery operations continue to use their explicitly selected CLI.
public sealed record DevelopmentLaunch(Installation Installation,CapabilitySet Capabilities)
{
    public static Settings ForLaunch(Settings settings,ScopedEnvironment? scope)
    {
        var copy=settings.Snapshot();
        if(scope==null)return copy;
        foreach(var item in scope.Tools)
        {
            switch(item.Id)
            {
                case "codex" when item.Variant=="ACP dependency":
                    throw new InvalidOperationException("The adapter's private CLI cannot replace a standalone selection.");
                case "codex":copy.CodexPath=item.Path;break;
                case "powershell":copy.PowerShellPath=item.Path;break;
                case "node":copy.LauncherNode=item.Path;break;
            }
        }
        return copy;
    }

    public static async Task<DevelopmentLaunch?> Bind(ScopedEnvironment scope,Settings baseline,CapabilityEngine engine,
        CancellationToken cancel)
    {
        if(!scope.Tools.Any(t=>t.Id=="codex"))return null;
        var settings=ForLaunch(baseline,scope);
        var candidate=Discovery.Classify(settings.CodexPath,"Development selection")??
            throw new InvalidOperationException("Select a supported standalone or public npm Codex launcher.");
        await scope.Recheck(cancel);
        settings=LauncherIdentity.CheckedSelection(settings,scope);
        var (install,help)=await Discovery.Verify(candidate,settings,cancel);
        if(!install.Eligible)throw new InvalidOperationException("The selected development CLI failed its version or help check. Review the launcher and its runtime.");
        var capabilities=await engine.Inspect(settings,install,help,false,cancel);
        await scope.Recheck(cancel);
        return new(install,capabilities);
    }

    public async Task<bool> IsCurrent(ScopedEnvironment scope,Settings baseline,CancellationToken cancel)
    {
        var settings=ForLaunch(baseline,scope);
        if(!Discovery.Paths.Equals(settings.CodexPath,Installation.Path) ||
            Discovery.Classify(settings.CodexPath,"Development selection") is not {} candidate)return false;
        await scope.Recheck(cancel);
        settings=LauncherIdentity.CheckedSelection(settings,scope);
        var result=await Discovery.Verify(candidate,settings,cancel,recheck:true);
        return result.Install.Eligible && result.Install.Version==Installation.Version &&
            Capabilities.Identity==CapabilityEngine.Identity(result.Install,result.Help,settings.LauncherNode);
    }
}
