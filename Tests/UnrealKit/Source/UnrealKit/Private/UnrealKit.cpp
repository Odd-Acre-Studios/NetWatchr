#include "Misc/NetworkVersion.h"
#include "Modules/ModuleManager.h"

/**
 * Unreal compares the builds of the engines too, and the Linux server's is made from source while a development client runs on the
 * launcher's. Here both always come from the same code.
 */
class FUnrealKitModule final : public FDefaultGameModuleImpl
{
public:
	virtual void StartupModule() override
	{
		FNetworkVersion::GetLocalNetworkVersionOverride.BindLambda([] { return FCrc::StrCrc32(TEXT("Unreal Kit Game")); });
	}

	virtual void ShutdownModule() override { FNetworkVersion::GetLocalNetworkVersionOverride.Unbind(); }
};

IMPLEMENT_PRIMARY_GAME_MODULE(FUnrealKitModule, UnrealKit, "UnrealKit");
