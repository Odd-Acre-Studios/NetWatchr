#include "GameKit.h"

#include "Containers/Ticker.h"
#include "HAL/FileManager.h"
#include "HAL/PlatformMisc.h"
#include "HAL/PlatformProcess.h"
#include "Interfaces/IPluginManager.h"
#include "Misc/App.h"
#include "Misc/CommandLine.h"
#include "Misc/ConfigCacheIni.h"
#include "Misc/FileHelper.h"
#include "Misc/Parse.h"
#include "Misc/Paths.h"
#include "Modules/ModuleManager.h"
#include "TelemetryHub.h"

#if !UE_SERVER
#include "Engine/Engine.h"
#include "Engine/GameViewportClient.h"
#include "Framework/Application/SlateApplication.h"
#include "ImageUtils.h"
#include "KitSteps.h"
#include "Widgets/SWindow.h"
#endif

IMPLEMENT_MODULE(FDefaultModuleImpl, OddAcreNetWatchr);

DEFINE_LOG_CATEGORY_STATIC(LogNetWatchr, Log, All);

namespace OddAcre::NetWatchr
{
	namespace
	{
		const TCHAR* Quit = TEXT("app.quit");

		/** How long a game gets to show that it heard a click. */
		constexpr double Reaction = 1.0;

		FString Argument(const TCHAR* Name)
		{
			FString Value;
			FParse::Value(FCommandLine::Get(), Name, Value, false);
			return Value;
		}
	}

	class FGameKit::FInside
	{
	public:
		explicit FInside(FKitGame InGame) : Game(MoveTemp(InGame)), Began(FPlatformTime::Seconds())
		{
			const TCHAR* Section = TEXT("/Script/EngineSettings.GeneralProjectSettings");
			FTelemetryIdentity Identity;
			GConfig->GetString(Section, TEXT("ProjectName"), Identity.Product, GGameIni);
			GConfig->GetString(Section, TEXT("ProjectVersion"), Identity.Version, GGameIni);
			Identity.Role = Game.Role;
			Identity.Label = Argument(TEXT("-label="));
			Identity.SessionsFolder = Argument(TEXT("-telemetrySessions="));
			if (Identity.SessionsFolder.IsEmpty())
			{
				Identity.SessionsFolder = FTelemetryHub::DefaultSessionsFolder();
			}
			Identity.Container = Argument(TEXT("-telemetryContainer="));
			FParse::Value(FCommandLine::Get(), TEXT("-telemetryPort="), Identity.Port);
			Identity.LogsFolder = Argument(TEXT("-telemetryLogs="));
			if (Identity.LogsFolder.IsEmpty())
			{
				Identity.LogsFolder = FPaths::ProjectSavedDir() / TEXT("Telemetry")
					/ FString::Printf(TEXT("%s-%s-%u"), *FDateTime::UtcNow().ToString(TEXT("%Y%m%d-%H%M%S")), *Game.Role, FPlatformProcess::GetCurrentProcessId());
			}
			const TSharedPtr<IPlugin> Plugin = IPluginManager::Get().FindPlugin(TEXT("OddAcreNetWatchr"));
			Identity.KitVersion = Plugin ? Plugin->GetDescriptor().VersionName : FString();
			Identity.SavesTo = FPaths::ConvertRelativePathToFull(Game.SavesTo);
#if !UE_SERVER
			Identity.Can = KitSteps::Names();
#endif
			TArray<FTelemetryCommand> Commands = Game.Commands;
			Commands.Add({Quit, TEXT("Quit the game"), {}, [](const TMap<FString, int32>&) {
				FPlatformMisc::RequestExit(false);
				return FTelemetryAnswer{true, TEXT("quitting")};
			}});
			Hub = MakeUnique<FTelemetryHub>(Identity, MoveTemp(Commands), Game.Read ? Game.Read : [] { return FTelemetryReadings(); },
				[this](const FString& Name, const TMap<FString, FString>& Values, FStepDone Done) { Ask(Name, Values, MoveTemp(Done)); });
			if (!Hub->IsListening())
			{
				UE_LOG(LogNetWatchr, Error, TEXT("NetWatchr can't reach this game: no port could be opened."));
			}
			Ticker = FTSTicker::GetCoreTicker().AddTicker(FTickerDelegate::CreateRaw(this, &FInside::Tick));
		}

		~FInside() { FTSTicker::RemoveTicker(Ticker); }

		void Event(const FString& Name, const FTelemetryFields& Fields) { EventAt(Now(), Name, Fields); }

		void EventAt(double Seconds, const FString& Name, const FTelemetryFields& Fields)
		{
			++Events;
			Hub->Event(Seconds, Name, Fields, FMath::Max(0.0, Now() - Seconds));
		}

	private:
		double Now() const { return Game.Seconds ? Game.Seconds() : FPlatformTime::Seconds() - Began; }

		bool Tick(float)
		{
			// The ticker's own time stops growing with a slow frame; the sample should say how slow it was.
			const double At = FPlatformTime::Seconds();
			const double Took = Last > 0.0 ? At - Last : 0.0;
			Last = At;
			Hub->Tick(Now(), Took);
#if !UE_SERVER
			Play(static_cast<float>(Took));
#endif
			return true;
		}

#if UE_SERVER
		void Ask(const FString&, const TMap<FString, FString>&, FStepDone Done) { Done(FTelemetryAnswer::Refused(TEXT("a server has no screen and no hands"))); }
#else
		struct FAsked
		{
			FString Name;
			TMap<FString, FString> Values;
			FStepDone Done;
		};

		void Ask(const FString& Name, const TMap<FString, FString>& Values, FStepDone InDone)
		{
			const FString Unfit = RunFolder().IsEmpty() ? TEXT("somebody may be playing this game: only one that drive started can be played by steps") : FHands::Unfit();
			if (!Unfit.IsEmpty())
			{
				InDone(FTelemetryAnswer::Refused(Unfit));
				return;
			}
			Waiting.Add({Name, Values, MoveTemp(InDone)});
		}

		void Play(float DeltaSeconds)
		{
			if (Hands)
			{
				Hands->Tick(DeltaSeconds);
			}
			if (!Doing && !Waiting.IsEmpty())
			{
				FAsked Next = MoveTemp(Waiting[0]);
				Waiting.RemoveAt(0);
				if (Next.Name == TEXT("shot"))
				{
					Next.Done(Picture());
					return;
				}
				if (!Hands)
				{
					Hands = MakeUnique<FHands>();
				}
				Answer = FTelemetryAnswer().Message;
				Done = MoveTemp(Next.Done);
				Doing.Emplace(Next.Name == TEXT("type") || (Next.Name == TEXT("click") && Next.Values.Contains(TEXT("words"))) ? Watched(Next.Name, Next.Values) : KitSteps::Start(*Hands, Next.Name, Next.Values));
			}
			if (Doing && !Doing->Continue())
			{
				const FTelemetryAnswer Result = Doing->Problem().IsEmpty() ? FTelemetryAnswer{true, Answer} : FTelemetryAnswer::Refused(Doing->Problem());
				Hands->Pressing = nullptr;
				Doing.Reset();
				Done(Result);
			}
		}

		/**
		 * A game can take a click or letters and do nothing with them, when its screen isn't listening yet, say. That may be right, so it isn't a failure, but
		 * whoever reads the answer hears it.
		 */
		FMotion Watched(FString Name, TMap<FString, FString> Values)
		{
			FString Before;
			int32 EventsBefore = 0;
			const auto Remember = [&] {
				Before = Hands->Screen().All();
				EventsBefore = Events;
			};
			// A click moves the mouse first, which may change words too. Letters have no such moment.
			const bool bTyped = Name == TEXT("type");
			if (bTyped)
			{
				Remember();
			}
			else
			{
				Hands->Pressing = Remember;
			}
			co_await KitSteps::Start(*Hands, Name, Values);
			const double End = FPlatformTime::Seconds() + Reaction;
			while (Events == EventsBefore && Hands->Screen().All() == Before)
			{
				if (FPlatformTime::Seconds() >= End)
				{
					Answer = FString::Printf(TEXT("%s, but in %.0f s no words changed and the game logged no event"), bTyped ? TEXT("typed") : TEXT("pressed"), Reaction);
					co_return;
				}
				co_await FNextFrame();
			}
		}

		FTelemetryAnswer Picture()
		{
			const TSharedPtr<SWindow> Window = GEngine->GameViewport ? GEngine->GameViewport->GetWindow() : nullptr;
			TArray<FColor> Colors;
			FIntVector Size;
			if (!Window || !FSlateApplication::Get().TakeScreenshot(Window.ToSharedRef(), Colors, Size))
			{
				return FTelemetryAnswer::Refused(TEXT("the game has no picture to take yet"));
			}
			for (FColor& Color : Colors)
			{
				Color.A = 255;
			}
			TArray64<uint8> Bytes;
			FImageUtils::PNGCompressImageArray(Size.X, Size.Y, Colors, Bytes);
			const FString File = RunFolder() / TEXT("shots") / FString::Printf(TEXT("shot-%03d.png"), ++Pictures);
			return FFileHelper::SaveArrayToFile(Bytes, *File) ? FTelemetryAnswer{true, File} : FTelemetryAnswer::Refused(TEXT("the picture couldn't be written to ") + File);
		}

		TUniquePtr<FHands> Hands;
		TArray<FAsked> Waiting;
		TOptional<FMotion> Doing;
		FStepDone Done;
		FString Answer;
		int32 Pictures = 0;
#endif

		FKitGame Game;
		TUniquePtr<FTelemetryHub> Hub;
		FTSTicker::FDelegateHandle Ticker;
		double Began;
		double Last = 0.0;
		int32 Events = 0;
	};

	TUniquePtr<FGameKit> FGameKit::Start(FKitGame Game)
	{
		if (GIsEditor || IsRunningCommandlet() || Argument(TEXT("-telemetry=")) == TEXT("off"))
		{
			return nullptr;
		}
		if (Game.Commands.ContainsByPredicate([](const FTelemetryCommand& Each) { return Each.Name == Quit; }))
		{
			UE_LOG(LogNetWatchr, Error, TEXT("The kit has %s itself: take it out of the game's commands. Nothing is told to NetWatchr until then."), Quit);
			return nullptr;
		}
		return TUniquePtr<FGameKit>(new FGameKit(MakeUnique<FInside>(MoveTemp(Game))));
	}

	FGameKit::FGameKit(TUniquePtr<FInside> InInside) : Inside(MoveTemp(InInside)) {}

	FGameKit::~FGameKit() = default;

	void FGameKit::Event(const FString& Name, const FTelemetryFields& Fields) { Inside->Event(Name, Fields); }

	void FGameKit::EventAt(double Seconds, const FString& Name, const FTelemetryFields& Fields) { Inside->EventAt(Seconds, Name, Fields); }

	const FString& FGameKit::RunFolder()
	{
		static const FString Folder = Argument(TEXT("-netwatchrRun="));
		return Folder;
	}
}
