#pragma once

#include "KitTelemetry.h"

namespace OddAcre::NetWatchr
{
	/** What only the game knows, for FGameKit::Start. */
	struct FKitGame
	{
		/** server, client, host or local. */
		FString Role;

		/**
		 * The folder the game really saves in now. Started with -saveFolder=FOLDER, it has to be that one, or NetWatchr refuses to
		 * play the game: it would play in the saves of whoever uses this computer.
		 */
		FString SavesTo;

		/** The game's own command table. The kit adds app.quit. */
		TArray<FTelemetryCommand> Commands;

		/** What the game measures at each sample, if anything. */
		TFunction<FTelemetryReadings()> Read;

		/** The time the game's own log counts in; without it, the time since the kit started. */
		TFunction<double()> Seconds;
	};

	/**
	 * NetWatchr's part of a game: it reports to NetWatchr, and in a run NetWatchr started (-netwatchrRun=FOLDER) it also plays with a
	 * player's hands and takes pictures. Only in development builds: a release has none of it, opens no port and takes no orders.
	 */
	class ODDACRENETWATCHR_API FGameKit
	{
	public:
		/**
		 * Starts reporting, once: a client as early as it can, a server once it can be joined. Null in the editor, when -telemetry=off
		 * says so, and after an error in the log when something the game gave is wrong.
		 */
		static TUniquePtr<FGameKit> Start(FKitGame Game);

		~FGameKit();
		UE_NONCOPYABLE(FGameKit);

		/** One of the game's events, which NetWatchr shows and a run can wait for. */
		void Event(const FString& Name, const FTelemetryFields& Fields = {});

		/** An event that happened before now, at this time of FKitGame::Seconds: what the game logged before it had the kit. */
		void EventAt(double Seconds, const FString& Name, const FTelemetryFields& Fields = {});

		/** The folder of the run NetWatchr started this game for, or empty when a person plays it. */
		static const FString& RunFolder();

	private:
		class FInside;
		explicit FGameKit(TUniquePtr<FInside> InInside);

		TUniquePtr<FInside> Inside;
	};
}
