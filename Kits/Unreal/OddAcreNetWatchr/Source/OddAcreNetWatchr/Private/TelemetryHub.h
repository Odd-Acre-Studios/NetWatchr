#pragma once

#include "Tasks/Pipe.h"
#include "KitTelemetry.h"

class FArchive;
class FJsonObject;
class FSocket;

namespace OddAcre::NetWatchr
{
	struct FTelemetryIdentity
	{
		FString Product;
		FString Version;
		FString Role;
		FString Label;
		FString LogsFolder;
		/** Where every Odd Acre game process on this machine registers. */
		FString SessionsFolder;
		/** In a container: its name, which stands for the process from outside, and the port opened for it. */
		FString Container;
		int32 Port = 0;
		FString KitVersion;
		FString SavesTo;
		/** What the hands can do here, by name. */
		TArray<FString> Can;
	};

	using FStepDone = TFunction<void(const FTelemetryAnswer&)>;
	using FStepRunner = TFunction<void(const FString& Name, const TMap<FString, FString>& Values, FStepDone Done)>;

	/**
	 * Registers this process, listens on this machine only, and says what happens: to whoever is connected, and to files split
	 * by kind. Everything but the writing of files happens in Tick, on the game's thread; a watcher too slow to keep up is dropped, never waited for.
	 */
	class FTelemetryHub
	{
	public:
		FTelemetryHub(const FTelemetryIdentity& InIdentity, TArray<FTelemetryCommand> InCommands, TFunction<FTelemetryReadings()> InRead, FStepRunner InRunStep);
		~FTelemetryHub();
		UE_NONCOPYABLE(FTelemetryHub);

		static FString DefaultSessionsFolder();

		/** Ago is how many seconds before now it happened. */
		void Event(double Seconds, const FString& Name, const FTelemetryFields& Fields, double Ago = 0.0);
		void Tick(double Seconds, double FrameSeconds);

		/** False when no port could be opened; the files are still written. */
		bool IsListening() const { return Listener != nullptr; }

	private:
		struct FWatcher;
		class FErrorCatcher;

		void Accept();
		/** False once the watcher has gone. */
		bool Serve(FWatcher& Watcher);
		void Answer(FWatcher& Watcher, const FString& Request);
		void Reply(int32 WatcherId, const FString& RequestId, const FString& Name, const FTelemetryFields& Arguments, const FTelemetryAnswer& Result);
		FTelemetryAnswer Run(const FJsonObject& Message, const FString& Name, TMap<FString, int32>& OutArguments);
		void Sample();
		void Record(const TCHAR* File, const FString& Line);
		void Keep(const TCHAR* File, const FString& Line);
		/** Hands over everything gathered so far. */
		void Write();

		FTelemetryIdentity Identity;
		TArray<FTelemetryCommand> Commands;
		TFunction<FTelemetryReadings()> Read;
		FStepRunner RunStep;
		TUniquePtr<FErrorCatcher> Errors;
		FSocket* Listener = nullptr;
		TArray<TUniquePtr<FWatcher>> Watchers;
		int32 LastWatcher = 0;
		/** Events from before anybody watched, for the first who does. */
		TArray<FString> Unheard;
		/** What each file has still to be given. */
		TMap<FString, TArray<uint8>> Unwritten;
		/** Touched only by what Writing runs: a slow disk holds up nobody's game. */
		TMap<FString, TUniquePtr<FArchive>> Files;
		UE::Tasks::FPipe Writing{TEXT("Telemetry")};
		FString SessionFile;
		double Now = 0.0;
		double NextSample = 0.0;
		double NextFlush = 0.0;
		double FrameTime = 0.0;
		double WorstFrame = 0.0;
		int32 Frames = 0;
	};
}
