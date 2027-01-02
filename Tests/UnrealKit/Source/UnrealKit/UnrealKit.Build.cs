using UnrealBuildTool;

public class UnrealKit : ModuleRules
{
    public UnrealKit(ReadOnlyTargetRules Target) : base(Target)
    {
        PCHUsage = PCHUsageMode.UseExplicitOrSharedPCHs;
        PublicDependencyModuleNames.AddRange(new string[] { "Core", "CoreUObject", "Engine", "UnrealKitCore" });
    }
}
