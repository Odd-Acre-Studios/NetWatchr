#include "TelemetryLines.h"

#include "HAL/PlatformProcess.h"
#include "Misc/DateTime.h"

namespace OddAcre::NetWatchr::TelemetryLines
{
	namespace
	{
		constexpr int32 Protocol = 1;

		double Rounded(double Value) { return FMath::RoundToDouble(Value * 10.0) / 10.0; }

		void Write(FWriter& Json, const FTelemetryIdentity& Identity)
		{
			static const FDateTime Started = FDateTime::UtcNow();
			Json.WriteValue(TEXT("protocol"), Protocol);
			Json.WriteValue(TEXT("product"), Identity.Product);
			Json.WriteValue(TEXT("version"), Identity.Version);
			Json.WriteValue(TEXT("role"), Identity.Role);
			Json.WriteValue(TEXT("label"), Identity.Label);
			Json.WriteValue(TEXT("pid"), static_cast<int64>(FPlatformProcess::GetCurrentProcessId()));
			Json.WriteValue(TEXT("startedUtc"), Started.ToIso8601());
			Json.WriteValue(TEXT("logs"), Identity.LogsFolder);
		}

		FString Object(TFunctionRef<void(FWriter&)> Fill)
		{
			FString Text;
			const TSharedRef<FWriter> Json = TJsonWriterFactory<TCHAR, TCondensedJsonPrintPolicy<TCHAR>>::Create(&Text);
			Json->WriteObjectStart();
			Fill(*Json);
			Json->WriteObjectEnd();
			Json->Close();
			return Text;
		}
	}

	FString Line(const TCHAR* Type, double Seconds, TFunctionRef<void(FWriter&)> Fill, double Ago)
	{
		return Object([&](FWriter& Json) {
			Json.WriteValue(TEXT("type"), Type);
			Json.WriteValue(TEXT("t"), FMath::RoundToDouble(Seconds * 1000.0) / 1000.0);
			Json.WriteValue(TEXT("utc"), (FDateTime::UtcNow() - FTimespan::FromSeconds(Ago)).ToIso8601());
			Fill(Json);
		});
	}

	FString Hello(const FTelemetryIdentity& Identity, const TArray<FTelemetryCommand>& Commands)
	{
		return Line(TEXT("hello"), 0.0, [&](FWriter& Json) {
			Write(Json, Identity);
			Json.WriteObjectStart(TEXT("kit"));
			Json.WriteValue(TEXT("version"), Identity.KitVersion);
			Json.WriteValue(TEXT("savesTo"), Identity.SavesTo);
			Json.WriteValue(TEXT("can"), Identity.Can);
			Json.WriteObjectEnd();
			Json.WriteArrayStart(TEXT("commands"));
			for (const FTelemetryCommand& Command : Commands)
			{
				Json.WriteObjectStart();
				Json.WriteValue(TEXT("name"), Command.Name);
				Json.WriteValue(TEXT("description"), Command.Description);
				Json.WriteValue(TEXT("runsOn"), Command.bHere ? TEXT("here") : TEXT("server"));
				Json.WriteArrayStart(TEXT("args"));
				for (const FTelemetryArgument& Argument : Command.Arguments)
				{
					Json.WriteObjectStart();
					Json.WriteValue(TEXT("name"), Argument.Name);
					Json.WriteValue(TEXT("label"), Argument.Label);
					Json.WriteValue(TEXT("min"), Argument.Min);
					Json.WriteValue(TEXT("max"), Argument.Max);
					Json.WriteValue(TEXT("default"), Argument.Default);
					Json.WriteValue(TEXT("step"), Argument.Step);
					Json.WriteValue(TEXT("presets"), Argument.Presets);
					Json.WriteValue(TEXT("options"), Argument.Options);
					Json.WriteObjectEnd();
				}
				Json.WriteArrayEnd();
				Json.WriteObjectEnd();
			}
			Json.WriteArrayEnd();
		});
	}

	FString Registration(const FTelemetryIdentity& Identity, int32 Port)
	{
		return Object([&](FWriter& Json) {
			Write(Json, Identity);
			Json.WriteValue(TEXT("port"), Port);
			if (!Identity.Container.IsEmpty())
			{
				Json.WriteValue(TEXT("container"), Identity.Container);
			}
		});
	}

	FString Event(double Seconds, const FString& Name, const FTelemetryFields& Fields, double Ago)
	{
		return Line(TEXT("event"), Seconds, [&](FWriter& Json) {
			Json.WriteValue(TEXT("name"), Name);
			Json.WriteObjectStart(TEXT("fields"));
			for (const TPair<FString, FString>& Field : Fields)
			{
				Json.WriteValue(Field.Key, Field.Value);
			}
			Json.WriteObjectEnd();
		}, Ago);
	}

	FString Sample(double Seconds, double FramesPerSecond, double WorstFrameMs, int32 Watchers, const FTelemetryReadings& Readings)
	{
		return Line(TEXT("sample"), Seconds, [&](FWriter& Json) {
			Json.WriteValue(TEXT("fps"), Rounded(FramesPerSecond));
			Json.WriteValue(TEXT("worstFrameMs"), Rounded(WorstFrameMs));
			Json.WriteValue(TEXT("watchers"), Watchers);
			Json.WriteObjectStart(TEXT("gauges"));
			for (const TPair<FString, double>& Gauge : Readings.Gauges)
			{
				Json.WriteValue(Gauge.Key, Rounded(Gauge.Value));
			}
			Json.WriteObjectEnd();
			Json.WriteArrayStart(TEXT("connections"));
			for (const TPair<int32, double>& Connection : Readings.Connections)
			{
				Json.WriteObjectStart();
				Json.WriteValue(TEXT("id"), Connection.Key);
				Json.WriteValue(TEXT("rttMs"), Rounded(Connection.Value));
				Json.WriteObjectEnd();
			}
			Json.WriteArrayEnd();
			Json.WriteObjectStart(TEXT("settings"));
			for (const TPair<FString, int32>& Setting : Readings.Settings)
			{
				Json.WriteValue(Setting.Key, Setting.Value);
			}
			Json.WriteObjectEnd();
		});
	}
}
