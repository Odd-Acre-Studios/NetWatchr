using UnrealBuildTool;

public class UnrealKitTarget : TargetRules
{
    public UnrealKitTarget(TargetInfo Target) : base(Target)
    {
        Type = TargetType.Game;
        DefaultBuildSettings = BuildSettingsVersion.Latest;
        IncludeOrderVersion = EngineIncludeOrderVersion.Latest;
        ExtraModuleNames.Add("UnrealKit");
    }
}
