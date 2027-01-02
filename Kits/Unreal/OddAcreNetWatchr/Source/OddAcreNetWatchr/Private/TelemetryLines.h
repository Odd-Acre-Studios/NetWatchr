#pragma once

#include "TelemetryHub.h"

#include "Policies/CondensedJsonPrintPolicy.h"
#include "Serialization/JsonWriter.h"

/** The protocol's lines: one JSON object each. */
namespace OddAcre::NetWatchr::TelemetryLines
{
	using FWriter = TJsonWriter<TCHAR, TCondensedJsonPrintPolicy<TCHAR>>;

	/** An object holding its type and time, and whatever Fill adds. Ago is how many seconds before now it was. */
	FString Line(const TCHAR* Type, double Seconds, TFunctionRef<void(FWriter&)> Fill, double Ago = 0.0);
	FString Hello(const FTelemetryIdentity& Identity, const TArray<FTelemetryCommand>& Commands);
	FString Registration(const FTelemetryIdentity& Identity, int32 Port);
	FString Event(double Seconds, const FString& Name, const FTelemetryFields& Fields, double Ago);
	FString Sample(double Seconds, double FramesPerSecond, double WorstFrameMs, int32 Watchers, const FTelemetryReadings& Readings);
}
