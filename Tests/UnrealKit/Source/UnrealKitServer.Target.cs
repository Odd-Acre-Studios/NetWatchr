using UnrealBuildTool;

public class UnrealKitServerTarget : TargetRules
{
    public UnrealKitServerTarget(TargetInfo Target) : base(Target)
    {
        Type = TargetType.Server;
        DefaultBuildSettings = BuildSettingsVersion.Latest;
        IncludeOrderVersion = EngineIncludeOrderVersion.Latest;
        ExtraModuleNames.Add("UnrealKit");
    }
}
