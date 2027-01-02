using UnrealBuildTool;

public class UnrealKitClientTarget : TargetRules
{
    public UnrealKitClientTarget(TargetInfo Target) : base(Target)
    {
        // What players get leaves the server's code out, which only an engine made from source compiles.
        Type = TargetType.Client;
        DefaultBuildSettings = BuildSettingsVersion.Latest;
        IncludeOrderVersion = EngineIncludeOrderVersion.Latest;
        ExtraModuleNames.Add("UnrealKit");
    }
}
