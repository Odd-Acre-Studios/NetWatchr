using UnrealBuildTool;

public class OddAcreNetWatchr : ModuleRules
{
    public OddAcreNetWatchr(ReadOnlyTargetRules Target) : base(Target)
    {
        if (Target.Configuration == UnrealTargetConfiguration.Shipping || Target.Configuration == UnrealTargetConfiguration.Test)
        {
            throw new BuildException("NetWatchr's kit never goes into a release: depend on it only in development configurations (Kits/Unreal/README.md in NetWatchr).");
        }
        PCHUsage = PCHUsageMode.UseExplicitOrSharedPCHs;
        PublicDependencyModuleNames.Add("Core");
        PrivateDependencyModuleNames.AddRange(new string[] { "Json", "Projects", "Sockets" });
        // A server has no screen, so it gets the telemetry and no hands.
        if (Target.Type != TargetType.Server)
        {
            PrivateDependencyModuleNames.AddRange(new string[] { "ApplicationCore", "CoreUObject", "Engine", "EnhancedInput", "InputCore", "Slate", "SlateCore" });
        }
    }
}
