#include "KitGame.h"

#include "AudioDevice.h"
#include "Engine/Engine.h"
#include "Engine/GameViewportClient.h"
#include "Engine/LocalPlayer.h"
#include "Engine/NetDriver.h"
#include "Engine/World.h"
#include "EnhancedInputComponent.h"
#include "EnhancedInputSubsystems.h"
#include "HAL/PlatformProcess.h"
#include "Greeting.h"
#include "IPAddress.h"
#include "InputAction.h"
#include "InputMappingContext.h"
#include "InputModifiers.h"
#include "KitScreens.h"
#include "Misc/CommandLine.h"
#include "Misc/FileHelper.h"
#include "Misc/Parse.h"
#include "Misc/Paths.h"
#include "SocketSubsystem.h"
#include "Sockets.h"

DEFINE_LOG_CATEGORY_STATIC(LogKitGame, Log, All);

namespace
{
	int32 FreePort()
	{
		ISocketSubsystem* Sockets = ISocketSubsystem::Get(PLATFORM_SOCKETSUBSYSTEM);
		const TSharedRef<FInternetAddr> Address = Sockets->CreateInternetAddr();
		Address->SetLoopbackAddress();
		Address->SetPort(0);
		const FUniqueSocket Probe = Sockets->CreateUniqueSocket(NAME_DGram, TEXT("KitFreePort"), Address->GetProtocolType());
		return Probe && Probe->Bind(*Address) ? Probe->GetPortNo() : 0;
	}
}

// The player

void AKitPlayer::SetupInputComponent()
{
	Super::SetupInputComponent();
	const ULocalPlayer* Local = GetLocalPlayer();
	UEnhancedInputLocalPlayerSubsystem* Input = Local ? Local->GetSubsystem<UEnhancedInputLocalPlayerSubsystem>() : nullptr;
	UEnhancedInputComponent* Ears = Cast<UEnhancedInputComponent>(InputComponent);
	if (!Input || !Ears)
	{
		return;
	}
	UInputMappingContext* Keys = NewObject<UInputMappingContext>(this, TEXT("Keys"));
	Wave = NewObject<UInputAction>(this, TEXT("wave"));
	// As a game does whose player changed a key.
	Keys->MapKey(Wave, FParse::Param(FCommandLine::Get(), TEXT("waveOnMouse")) ? EKeys::RightMouseButton : EKeys::G);
	Keys->MapKey(Wave, EKeys::Gamepad_FaceButton_Top);
	Move = NewObject<UInputAction>(this, TEXT("IA_Move"));
	Move->ValueType = EInputActionValueType::Axis2D;
	const auto Way = [&](const FKey& Key, bool bUpright, bool bBack) {
		FEnhancedActionKeyMapping& Mapping = Keys->MapKey(Move, Key);
		if (bUpright)
		{
			Mapping.Modifiers.Add(NewObject<UInputModifierSwizzleAxis>(Keys));
		}
		if (bBack)
		{
			Mapping.Modifiers.Add(NewObject<UInputModifierNegate>(Keys));
		}
	};
	Way(EKeys::T, true, false);
	Way(EKeys::V, true, true);
	Way(EKeys::F, false, true);
	Way(EKeys::H, false, false);
	Way(EKeys::Gamepad_Left2D, false, false);
	Input->AddMappingContext(Keys, 0);
	Ears->BindActionValueLambda(Wave, ETriggerEvent::Started, [this](const FInputActionValue&) {
		++Waves;
		if (const UKitGameInstance* Game = GetGameInstance<UKitGameInstance>(); Game && Game->IsPlaying())
		{
			ServerWave(Game->Named());
		}
	});
	Ears->BindActionValueLambda(Move, ETriggerEvent::Triggered, [this](const FInputActionValue& Value) { Walked += Value.Get<FVector2D>().Y * GetWorld()->GetDeltaSeconds(); });
}

void AKitPlayer::Begin()
{
	Walked = Turned = 0.0f;
	Jumps = Waves = 0;
}

void AKitPlayer::ServerWave_Implementation(const FString& Who)
{
	UKitGameInstance* Game = GetGameInstance<UKitGameInstance>();
	const int32 Times = Game->CountWave();
	if (IsRunningDedicatedServer())
	{
		Game->Say(TEXT("player.waved"), {{TEXT("who"), Who}, {TEXT("times"), LexToString(Times)}});
	}
	for (FConstPlayerControllerIterator Each = GetWorld()->GetPlayerControllerIterator(); Each; ++Each)
	{
		if (AKitPlayer* Other = Cast<AKitPlayer>(Each->Get()))
		{
			Other->ClientWaved(Who, Times);
		}
	}
}

void AKitPlayer::ClientWaved_Implementation(const FString& Who, int32 Times) { GetGameInstance<UKitGameInstance>()->Hear(Who, Times); }

void AKitPlayer::PlayerTick(float DeltaSeconds)
{
	Super::PlayerTick(DeltaSeconds);
	UKitGameInstance* Game = GetGameInstance<UKitGameInstance>();
	if (!Game || !Game->IsPlaying())
	{
		return;
	}
	if (WasInputKeyJustPressed(EKeys::Escape))
	{
		Game->ShowTitle();
		return;
	}
	float Across = 0.0f;
	float Down = 0.0f;
	GetInputMouseDelta(Across, Down);
	Turned += Across;
	Walked += (IsInputKeyDown(EKeys::W) ? 1.0f : 0.0f) * DeltaSeconds * (IsInputKeyDown(EKeys::LeftShift) ? 2.0f : 1.0f);
	if (WasInputKeyJustPressed(EKeys::SpaceBar) || WasInputKeyJustPressed(EKeys::Gamepad_FaceButton_Bottom))
	{
		Game->Say(TEXT("player.jumped"), {{TEXT("times"), LexToString(++Jumps)}});
	}
	if (const bool bNow = GetInputAnalogKeyState(EKeys::Gamepad_RightTriggerAxis) > 0.9f; bNow != bSqueezed)
	{
		bSqueezed = bNow;
		Game->Say(TEXT("trigger.squeezed"), {{TEXT("now"), bNow ? TEXT("yes") : TEXT("no")}});
	}
	Game->Note(FString::Printf(TEXT("Walked %.1f m, jumped %d, turned %.0f, waved %d"), Walked, Jumps, Turned, Waves));
}

AKitGameMode::AKitGameMode()
{
	PlayerControllerClass = AKitPlayer::StaticClass();
	DefaultPawnClass = nullptr;
}

void AKitGameMode::PostLogin(APlayerController* Player)
{
	Super::PostLogin(Player);
	if (IsRunningDedicatedServer())
	{
		GetGameInstance<UKitGameInstance>()->Say(TEXT("player.joined"), {{TEXT("players"), LexToString(GetNumPlayers())}});
	}
}

// The game

void UKitGameInstance::OnStart()
{
	Super::OnStart();
	Awoke = FPlatformTime::Seconds() - GStartTime;
	if (!FParse::Value(FCommandLine::Get(), TEXT("-saveFolder="), Saves, false))
	{
		Saves = FPaths::ProjectSavedDir() / TEXT("Names");
	}
	if (FParse::Value(FCommandLine::Get(), TEXT("-player="), PlayerProcess))
	{
		Watching = FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateUObject(this, &UKitGameInstance::WatchPlayer), 0.5f);
	}
	Waiting = FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateUObject(this, &UKitGameInstance::BeginScreens));
}

bool UKitGameInstance::BeginScreens(float)
{
	if (IsDedicatedServerInstance())
	{
		const UNetDriver* Driver = GetWorld() ? GetWorld()->GetNetDriver() : nullptr;
		if (!Driver || !Driver->IsServer() || !Driver->LocalAddr.IsValid())
		{
			return true;
		}
		StartKit(TEXT("server"));
		return false;
	}
	UGameViewportClient* View = GetGameViewportClient();
	// What is on the screen goes away when a game joins a server.
	const bool bAlone = OwnServer.IsValid();
	if (!View || (bAlone && GetWorld()->GetNetMode() != NM_Client) || !GetFirstLocalPlayerController() || (GetWorldContext() && GetWorldContext()->PendingNetGame))
	{
		return true;
	}
	if (!bAlone)
	{
		StartKit(GetWorld()->GetNetMode() == NM_Client ? TEXT("client") : TEXT("local"));
	}
	// The title it was on when it joined its own server.
	if (Screens)
	{
		View->RemoveViewportWidgetContent(Screens.ToSharedRef());
	}
	SAssignNew(Screens, SKitScreens).OnChosen(FKitSaid::CreateUObject(this, &UKitGameInstance::Choose)).OnNamed(FKitSaid::CreateUObject(this, &UKitGameInstance::Play));
	View->AddViewportWidgetContent(Screens.ToSharedRef());
	ShowTitle();
	return false;
}

void UKitGameInstance::Shutdown()
{
	FTSTicker::RemoveTicker(Waiting);
	FTSTicker::RemoveTicker(Watching);
	FPlatformProcess::CloseProc(OwnServer);
#if !UE_BUILD_SHIPPING && !UE_BUILD_TEST
	Kit.Reset();
#endif
	Super::Shutdown();
}

void UKitGameInstance::StartKit(const FString& Role)
{
#if !UE_BUILD_SHIPPING && !UE_BUILD_TEST
	using namespace OddAcre::NetWatchr;
	const TArray<FString> Places = {TEXT("Title"), TEXT("Name"), TEXT("The Old Mill")};
	FTelemetryArgument Place{TEXT("place"), TEXT("Place"), 0, Places.Num() - 1};
	Place.Options = Places;
	FKitGame Game;
	Game.Role = Role;
	Game.SavesTo = Saves;
	Game.Seconds = [] { return FPlatformTime::Seconds() - GStartTime; };
	Game.Commands = {
		{TEXT("sound.check"), TEXT("Refuses when this game could be heard"), {}, [](const TMap<FString, int32>&) {
			return GEngine->GetMainAudioDevice() ? FTelemetryAnswer::Refused(TEXT("this game can be heard")) : FTelemetryAnswer();
		}},
	};
	if (Role != TEXT("server"))
	{
		Game.Commands.Add({TEXT("place.go"), TEXT("Goes to a place"), {Place}, [this, Places](const TMap<FString, int32>& Given) {
			const int32 To = Given[TEXT("place")];
			To == 0 ? ShowTitle() : To == 1 ? Choose(TEXT("New game")) : Play(Places[To]);
			return FTelemetryAnswer();
		}});
	}
	Kit = FGameKit::Start(MoveTemp(Game));
	if (Kit)
	{
		Kit->EventAt(Awoke, TEXT("game.awoke"));
	}
#endif
}

/** Starts the server that lies in the game's own folder, which only this computer can reach, and joins it. */
bool UKitGameInstance::PlayAlone()
{
	const FString Program = FPaths::ConvertRelativePathToFull(FPaths::ProjectDir() / TEXT("../Server/UnrealKit/Binaries/Win64/UnrealKitServer"))
		+ (UE_BUILD_SHIPPING ? TEXT("-Win64-Shipping.exe") : TEXT(".exe"));
	const int32 Port = FreePort();
	if (OwnServer.IsValid() || Port == 0 || !FPaths::FileExists(Program))
	{
		return false;
	}
	const FString Folder = FPaths::ConvertRelativePathToFull(Saves / TEXT("Alone"));
	FString Arguments = FString::Printf(TEXT("UnrealKit -player=%u -port=%d -multihome=127.0.0.1 -saveFolder=\"%s\" -abslog=\"%s\" -unattended"),
		FPlatformProcess::GetCurrentProcessId(), Port, *Folder, *(Folder / TEXT("server.log")));
#if !UE_BUILD_SHIPPING && !UE_BUILD_TEST
	if (FString Sessions; FParse::Value(FCommandLine::Get(), TEXT("-telemetrySessions="), Sessions))
	{
		Arguments += FString::Printf(TEXT(" -telemetrySessions=\"%s\""), *Sessions);
	}
#endif
	OwnServer = FPlatformProcess::CreateProc(*Program, *Arguments, true, true, true, nullptr, 0, nullptr, nullptr);
	if (!OwnServer.IsValid())
	{
		return false;
	}
	GetFirstLocalPlayerController()->ClientTravel(FString::Printf(TEXT("127.0.0.1:%d"), Port), TRAVEL_Absolute);
	Waiting = FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateUObject(this, &UKitGameInstance::BeginScreens));
	return true;
}

/** On the game's own server: it ends when the game does, however that ended. */
bool UKitGameInstance::WatchPlayer(float)
{
	if (FPlatformProcess::IsApplicationRunning(PlayerProcess))
	{
		return true;
	}
	FPlatformMisc::RequestExit(false);
	return false;
}

void UKitGameInstance::ShowTitle()
{
	bPlaying = false;
	FString Name;
	Screens->Title(FFileHelper::LoadFileToString(Name, *SaveFile()) ? TEXT("Welcome back, ") + Name : TEXT("No save yet"));
	APlayerController* Player = GetFirstLocalPlayerController();
	Player->SetInputMode(FInputModeUIOnly());
	Player->SetShowMouseCursor(true);
	Say(TEXT("screen.opened"), {{TEXT("screen"), TEXT("title")}});
}

void UKitGameInstance::Choose(const FString& What)
{
	if (What == TEXT("Nothing"))
	{
		return;
	}
	Say(TEXT("button.pressed"), {{TEXT("button"), What}});
	if (What == TEXT("Fade"))
	{
		Screens->Fade(2.0f);
	}
	else if (What == TEXT("Quit"))
	{
		FPlatformMisc::RequestExit(false);
	}
	else if (What == TEXT("Alone"))
	{
		if (!PlayAlone())
		{
			Screens->Note(TEXT("There is no server here"));
		}
	}
	else if (What == TEXT("New game"))
	{
		Screens->AskName();
		Say(TEXT("screen.opened"), {{TEXT("screen"), TEXT("name")}});
	}
	else
	{
		Screens->Note(TEXT("You pressed ") + What);
	}
}

void UKitGameInstance::Play(const FString& Name)
{
	FFileHelper::SaveStringToFile(Name, *SaveFile());
	PlayerName = Name;
	bPlaying = true;
	Screens->World(UnrealKit::GreetingTo(Name));
	APlayerController* Player = GetFirstLocalPlayerController();
	Player->SetInputMode(FInputModeGameOnly());
	Player->SetShowMouseCursor(false);
	CastChecked<AKitPlayer>(Player)->Begin();
	Say(TEXT("game.started"), {{TEXT("name"), Name}});
}

void UKitGameInstance::Hear(const FString& Who, int32 Times)
{
	if (!Screens)
	{
		return;
	}
	Screens->Hear(FString::Printf(TEXT("%s waved, %d in this world"), *Who, Times));
	Say(TEXT("wave.seen"), {{TEXT("who"), Who}, {TEXT("times"), LexToString(Times)}});
}

int32 UKitGameInstance::CountWave()
{
	const FString File = Saves / TEXT("waves.txt");
	FString Before;
	FFileHelper::LoadFileToString(Before, *File, FFileHelper::EHashOptions::None, FILEREAD_Silent);
	const int32 Now = FCString::Atoi(*Before) + 1;
	FFileHelper::SaveStringToFile(LexToString(Now), *File);
	return Now;
}

void UKitGameInstance::Note(const FString& Text) { Screens->Note(Text); }

void UKitGameInstance::Say(const FString& Name, const TArray<TPair<FString, FString>>& Fields)
{
	UE_LOG(LogKitGame, Display, TEXT("[play] %s"), *Name);
#if !UE_BUILD_SHIPPING && !UE_BUILD_TEST
	if (Kit)
	{
		Kit->Event(Name, Fields);
	}
#endif
}
