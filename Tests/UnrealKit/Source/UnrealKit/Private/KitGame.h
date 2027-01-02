#pragma once

#include "Containers/Ticker.h"
#include "Engine/GameInstance.h"
#include "GameFramework/GameModeBase.h"
#include "GameFramework/PlayerController.h"

#if !UE_BUILD_SHIPPING && !UE_BUILD_TEST
#include "GameKit.h"
#endif

#include "KitGame.generated.h"

class SKitScreens;
class UInputAction;

/** The player, who walks, jumps, waves and turns around: by keys it reads itself, and by two actions of Enhanced Input. */
UCLASS()
class AKitPlayer final : public APlayerController
{
	GENERATED_BODY()

public:
	virtual void SetupInputComponent() override;
	virtual void PlayerTick(float DeltaSeconds) override;
	void Begin();

	/** A wave goes to the server, which counts it and tells everybody. */
	UFUNCTION(Server, Reliable)
	void ServerWave(const FString& Who);

	UFUNCTION(Client, Reliable)
	void ClientWaved(const FString& Who, int32 Times);

	float Walked = 0.0f;
	float Turned = 0.0f;
	int32 Jumps = 0;
	int32 Waves = 0;

private:
	UPROPERTY()
	TObjectPtr<UInputAction> Wave;

	UPROPERTY()
	TObjectPtr<UInputAction> Move;

	bool bSqueezed = false;
};

UCLASS()
class AKitGameMode final : public AGameModeBase
{
	GENERATED_BODY()

public:
	AKitGameMode();
	virtual void PostLogin(APlayerController* Player) override;
};

/**
 * The smallest game that has what real ones have: a title, a name to type, a place to walk in and a save. It shows on the screen what reached it.
 */
UCLASS()
class UKitGameInstance final : public UGameInstance
{
	GENERATED_BODY()

public:
	virtual void OnStart() override;
	virtual void Shutdown() override;

	bool IsPlaying() const { return bPlaying; }
	void ShowTitle();
	void Note(const FString& Text);
	void Hear(const FString& Who, int32 Times);

	/** One more wave in this world, which the server keeps in its save. */
	int32 CountWave();
	const FString& Named() const { return PlayerName; }
	void Say(const FString& Name, const TArray<TPair<FString, FString>>& Fields = {});

private:
	bool BeginScreens(float);
	void StartKit(const FString& Role);
	void Choose(const FString& What);
	bool PlayAlone();
	bool WatchPlayer(float);
	void Play(const FString& Name);
	FString SaveFile() const { return Saves / TEXT("name.txt"); }

	FTSTicker::FDelegateHandle Waiting;
	FTSTicker::FDelegateHandle Watching;
	FProcHandle OwnServer;
	uint32 PlayerProcess = 0;
	TSharedPtr<SKitScreens> Screens;
	FString Saves;
	FString PlayerName;
	double Awoke = 0.0;
	bool bPlaying = false;

#if !UE_BUILD_SHIPPING && !UE_BUILD_TEST
	TUniquePtr<OddAcre::NetWatchr::FGameKit> Kit;
#endif
};
