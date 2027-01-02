using UnrealBuildTool;

public class UnrealKitEditorTarget : TargetRules
{
    public UnrealKitEditorTarget(TargetInfo Target) : base(Target)
    {
        Type = TargetType.Editor;
        DefaultBuildSettings = BuildSettingsVersion.Latest;
        IncludeOrderVersion = EngineIncludeOrderVersion.Latest;
        ExtraModuleNames.Add("UnrealKit");
    }
}
