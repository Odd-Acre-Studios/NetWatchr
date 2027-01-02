using UnrealBuildTool;

public class UnrealKitCore : ModuleRules
{
    public UnrealKitCore(ReadOnlyTargetRules Target) : base(Target)
    {
        PCHUsage = PCHUsageMode.UseExplicitOrSharedPCHs;
        PublicDependencyModuleNames.AddRange(new string[] { "Core" });
    }
}
