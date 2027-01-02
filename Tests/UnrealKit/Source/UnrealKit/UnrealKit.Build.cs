using UnrealBuildTool;

public class UnrealKit : ModuleRules
{
    public UnrealKit(ReadOnlyTargetRules Target) : base(Target)
    {
        PCHUsage = PCHUsageMode.UseExplicitOrSharedPCHs;
        PublicDependencyModuleNames.AddRange(new string[] { "Core", "CoreUObject", "Engine", "UnrealKitCore" });
        PrivateDependencyModuleNames.AddRange(new string[] { "EnhancedInput", "InputCore", "Slate", "SlateCore", "Sockets" });
        if (Target.Configuration != UnrealTargetConfiguration.Shipping && Target.Configuration != UnrealTargetConfiguration.Test)
        {
            PrivateDependencyModuleNames.Add("OddAcreNetWatchr");
        }
    }
}
