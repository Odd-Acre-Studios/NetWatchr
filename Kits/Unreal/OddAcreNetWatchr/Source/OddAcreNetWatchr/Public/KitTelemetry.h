#pragma once

#include "CoreMinimal.h"

/** What a game tells NetWatchr. The protocol (1) is in NetWatchr's Docs/TECHARCH.md, "The game side". */
namespace OddAcre::NetWatchr
{
	using FTelemetryFields = TArray<TPair<FString, FString>>;

	/** A whole number a command takes. With options, a choice: one name for each value from Min up. */
	struct FTelemetryArgument
	{
		FString Name;
		FString Label;
		int32 Min = 0;
		int32 Max = 0;
		int32 Default = 0;
		int32 Step = 1;
		TArray<int32> Presets;
		TArray<FString> Options;
	};

	struct FTelemetryAnswer
	{
		bool bRan = true;
		FString Message = TEXT("ran");

		static FTelemetryAnswer Refused(const FString& Why) { return {false, Why}; }
	};

	/** One line of the game's own command table, what its F1 panel can do. */
	struct FTelemetryCommand
	{
		FString Name;
		FString Description;
		TArray<FTelemetryArgument> Arguments;
		TFunction<FTelemetryAnswer(const TMap<FString, int32>&)> Run;
		/** Whether it acts on this process, or on the server through this process's player. */
		bool bHere = true;
	};

	struct FTelemetryReadings
	{
		TMap<FString, double> Gauges;
		/** Round trip in milliseconds, by connection. */
		TMap<int32, double> Connections;
		/** What each command argument is set to now, as command.argument. */
		TMap<FString, int32> Settings;
	};
}
