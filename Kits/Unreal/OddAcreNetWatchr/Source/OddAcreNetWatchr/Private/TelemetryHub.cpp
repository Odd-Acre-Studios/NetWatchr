#include "TelemetryHub.h"

#include "Containers/StringConv.h"
#include "Dom/JsonObject.h"
#include "HAL/FileManager.h"
#include "HAL/PlatformMisc.h"
#include "HAL/PlatformProcess.h"
#include "IPAddress.h"
#include "Misc/FileHelper.h"
#include "Misc/OutputDevice.h"
#include "Misc/OutputDeviceRedirector.h"
#include "Misc/Paths.h"
#include "TelemetryLines.h"
#include "Serialization/JsonReader.h"
#include "Serialization/JsonSerializer.h"
#include "SocketSubsystem.h"
#include "Sockets.h"

namespace OddAcre::NetWatchr
{
	namespace
	{
		constexpr double SampleEvery = 0.25;
		constexpr double FlushEvery = 1.0;
		constexpr int32 MostWatchers = 8;
		constexpr int32 LongestRequest = 8192;
		constexpr int32 MostUnheard = 500;
		constexpr int32 MostUnsent = 4 * 1024 * 1024;

		void Close(FSocket*& Socket)
		{
			if (Socket)
			{
				Socket->Close();
				ISocketSubsystem::Get(PLATFORM_SOCKETSUBSYSTEM)->DestroySocket(Socket);
				Socket = nullptr;
			}
		}

		/** By an event's prefix, so each file holds one kind of thing. */
		const TCHAR* FileFor(const FString& Name)
		{
			return Name.StartsWith(TEXT("net.")) ? TEXT("connections.jsonl") : Name.StartsWith(TEXT("command.")) ? TEXT("commands.jsonl") : TEXT("play.jsonl");
		}
	}

	struct FTelemetryHub::FWatcher
	{
		FWatcher(int32 InId, FSocket* InSocket) : Id(InId), Socket(InSocket) {}
		~FWatcher() { Close(Socket); }

		void Queue(const FString& Line)
		{
			const FTCHARToUTF8 Bytes(*Line);
			Unsent.Append(reinterpret_cast<const uint8*>(Bytes.Get()), Bytes.Length());
			Unsent.Add('\n');
		}

		const int32 Id;
		FSocket* Socket;
		TArray<uint8> Unsent;
		TArray<uint8> Received;
	};

	/** Errors anything logged, from any thread, kept until the next tick. */
	class FTelemetryHub::FErrorCatcher : public FOutputDevice
	{
	public:
		FErrorCatcher() { GLog->AddOutputDevice(this); }
		virtual ~FErrorCatcher() override
		{
			if (GLog)
			{
				GLog->RemoveOutputDevice(this);
			}
		}

		virtual void Serialize(const TCHAR* Text, ELogVerbosity::Type Verbosity, const FName& Category) override
		{
			if ((Verbosity & ELogVerbosity::VerbosityMask) <= ELogVerbosity::Error)
			{
				FScopeLock Lock(&Guard);
				Caught.Add(Category.ToString() + TEXT(": ") + Text);
			}
		}
		virtual bool CanBeUsedOnAnyThread() const override { return true; }

		TArray<FString> Take()
		{
			FScopeLock Lock(&Guard);
			return MoveTemp(Caught);
		}

	private:
		FCriticalSection Guard;
		TArray<FString> Caught;
	};

	FString FTelemetryHub::DefaultSessionsFolder()
	{
		const FString Root = FPlatformMisc::GetEnvironmentVariable(TEXT("LOCALAPPDATA"));
		return Root.IsEmpty() ? FString() : FPaths::Combine(Root, TEXT("OddAcre/Telemetry/Sessions"));
	}

	FTelemetryHub::FTelemetryHub(const FTelemetryIdentity& InIdentity, TArray<FTelemetryCommand> InCommands, TFunction<FTelemetryReadings()> InRead, FStepRunner InRunStep)
		: Identity(InIdentity), Commands(MoveTemp(InCommands)), Read(MoveTemp(InRead)), RunStep(MoveTemp(InRunStep)), Errors(MakeUnique<FErrorCatcher>())
	{
		Identity.LogsFolder = FPaths::ConvertRelativePathToFull(Identity.LogsFolder);
		IFileManager::Get().MakeDirectory(*Identity.LogsFolder, true);
		ISocketSubsystem* Sockets = ISocketSubsystem::Get(PLATFORM_SOCKETSUBSYSTEM);
		const TSharedRef<FInternetAddr> Address = Sockets->CreateInternetAddr();
		// A container's own loopback can't be reached from outside it; whoever starts it opens the port to this machine only.
		if (Identity.Container.IsEmpty())
		{
			Address->SetLoopbackAddress();
		}
		else
		{
			Address->SetAnyAddress();
		}
		Address->SetPort(Identity.Port);
		Listener = Sockets->CreateSocket(NAME_Stream, TEXT("NetWatchr"), Address->GetProtocolType());
		if (!Listener || !Listener->SetNonBlocking(true) || !Listener->Bind(*Address) || !Listener->Listen(MostWatchers))
		{
			Close(Listener);
			return;
		}
		const FString Text = TelemetryLines::Registration(Identity, Listener->GetPortNo());
		FFileHelper::SaveStringToFile(Text, *(Identity.LogsFolder / TEXT("session.json")), FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM);
		if (Identity.SessionsFolder.IsEmpty())
		{
			// A server on its own in a container: nobody looks for it, and it keeps its logs all the same.
			return;
		}
		// Written aside and moved, so nobody reads half of it.
		SessionFile = FPaths::Combine(Identity.SessionsFolder,
			// Process ids start over in every container.
			(Identity.Container.IsEmpty() ? LexToString(FPlatformProcess::GetCurrentProcessId()) : Identity.Container) + TEXT(".json"));
		FFileHelper::SaveStringToFile(Text, *(SessionFile + TEXT(".tmp")), FFileHelper::EEncodingOptions::ForceUTF8WithoutBOM);
		IFileManager::Get().Move(*SessionFile, *(SessionFile + TEXT(".tmp")));
	}

	FTelemetryHub::~FTelemetryHub()
	{
		Watchers.Empty();
		Close(Listener);
		Write();
		Writing.WaitUntilEmpty();
		if (!SessionFile.IsEmpty())
		{
			IFileManager::Get().Delete(*SessionFile, false, true, true);
		}
	}

	void FTelemetryHub::Event(double Seconds, const FString& Name, const FTelemetryFields& Fields, double Ago)
	{
		const FString Line = TelemetryLines::Event(Seconds, Name, Fields, Ago);
		if (LastWatcher == 0 && Unheard.Num() < MostUnheard)
		{
			Unheard.Add(Line);
		}
		Record(FileFor(Name), Line);
	}

	void FTelemetryHub::Tick(double Seconds, double FrameSeconds)
	{
		Now = Seconds;
		++Frames;
		FrameTime += FrameSeconds;
		WorstFrame = FMath::Max(WorstFrame, FrameSeconds);
		for (const FString& Error : Errors->Take())
		{
			Record(TEXT("problems.jsonl"), TelemetryLines::Line(TEXT("problem"), Now, [&](TelemetryLines::FWriter& Json) {
				Json.WriteValue(TEXT("kind"), TEXT("error"));
				Json.WriteValue(TEXT("text"), Error);
			}));
		}
		Accept();
		if (Now >= NextSample)
		{
			NextSample = Now + SampleEvery;
			Sample();
		}
		// Serving one can write to all of them, so nobody leaves the list until everybody was served.
		TArray<const FWatcher*, TInlineAllocator<MostWatchers>> Gone;
		for (const TUniquePtr<FWatcher>& Watcher : Watchers)
		{
			if (!Serve(*Watcher))
			{
				Gone.Add(Watcher.Get());
			}
		}
		Watchers.RemoveAll([&Gone](const TUniquePtr<FWatcher>& Watcher) { return Gone.Contains(Watcher.Get()); });
		if (Now >= NextFlush)
		{
			NextFlush = Now + FlushEvery;
			Write();
		}
	}

	void FTelemetryHub::Accept()
	{
		bool bWaiting = false;
		while (Listener && Watchers.Num() < MostWatchers && Listener->HasPendingConnection(bWaiting) && bWaiting)
		{
			FSocket* Socket = Listener->Accept(TEXT("NetWatchr"));
			if (!Socket)
			{
				return;
			}
			Socket->SetNonBlocking(true);
			FWatcher& Watcher = *Watchers.Add_GetRef(MakeUnique<FWatcher>(++LastWatcher, Socket));
			Watcher.Queue(TelemetryLines::Hello(Identity, Commands));
			for (const FString& Line : Unheard)
			{
				Watcher.Queue(Line);
			}
			Unheard.Empty();
		}
	}

	bool FTelemetryHub::Serve(FWatcher& Watcher)
	{
		uint8 Buffer[4096];
		int32 Count = 0;
		do
		{
			if (!Watcher.Socket->Recv(Buffer, sizeof(Buffer), Count))
			{
				return false;
			}
			Watcher.Received.Append(Buffer, Count);
		} while (Count == sizeof(Buffer) && Watcher.Received.Num() <= LongestRequest);

		int32 End = INDEX_NONE;
		while (Watcher.Received.Find('\n', End))
		{
			const FUTF8ToTCHAR Text(reinterpret_cast<const ANSICHAR*>(Watcher.Received.GetData()), End);
			const FString Request = FString::ConstructFromPtrSize(Text.Get(), Text.Length()).TrimEnd();
			Watcher.Received.RemoveAt(0, End + 1);
			Answer(Watcher, Request);
		}
		if (Watcher.Received.Num() > LongestRequest)
		{
			return false;
		}
		int32 Sent = 0;
		if (!Watcher.Unsent.IsEmpty() && Watcher.Socket->Send(Watcher.Unsent.GetData(), Watcher.Unsent.Num(), Sent) && Sent > 0)
		{
			Watcher.Unsent.RemoveAt(0, Sent);
		}
		return Watcher.Unsent.Num() <= MostUnsent;
	}

	void FTelemetryHub::Answer(FWatcher& Watcher, const FString& Request)
	{
		TSharedPtr<FJsonObject> Message;
		if (!FJsonSerializer::Deserialize(TJsonReaderFactory<>::Create(Request), Message) || !Message.IsValid())
		{
			Reply(Watcher.Id, FString(), FString(), {}, FTelemetryAnswer::Refused(TEXT("not a readable command")));
			return;
		}
		FString Type;
		FString Id;
		FString Name;
		Message->TryGetStringField(TEXT("type"), Type);
		Message->TryGetStringField(TEXT("requestId"), Id);
		Message->TryGetStringField(TEXT("name"), Name);
		if (Type == TEXT("hands"))
		{
			TMap<FString, FString> Values;
			FTelemetryFields Fields;
			const TSharedPtr<FJsonObject>* Given = nullptr;
			if (Message->TryGetObjectField(TEXT("args"), Given))
			{
				for (const auto& Field : (*Given)->Values)
				{
					FString Value;
					Field.Value->TryGetString(Value);
					Values.Add(FString(*Field.Key), Value);
					Fields.Emplace(FString(*Field.Key), Value);
				}
			}
			// Answered when it is done, which may be after whoever asked has gone.
			RunStep(Name, Values, [this, Watching = Watcher.Id, Id, Name, Fields](const FTelemetryAnswer& Result) { Reply(Watching, Id, TEXT("hands.") + Name, Fields, Result); });
			return;
		}
		TMap<FString, int32> Arguments;
		const FTelemetryAnswer Result = Type == TEXT("command") ? Run(*Message, Name, Arguments) : FTelemetryAnswer::Refused(TEXT("only commands and hands are accepted"));
		FTelemetryFields Fields;
		for (const TPair<FString, int32>& Argument : Arguments)
		{
			Fields.Emplace(Argument.Key, LexToString(Argument.Value));
		}
		Reply(Watcher.Id, Id, Name, Fields, Result);
	}

	void FTelemetryHub::Reply(int32 WatcherId, const FString& RequestId, const FString& Name, const FTelemetryFields& Arguments, const FTelemetryAnswer& Result)
	{
		if (const TUniquePtr<FWatcher>* Watcher = Watchers.FindByPredicate([WatcherId](const TUniquePtr<FWatcher>& Each) { return Each->Id == WatcherId; }))
		{
			(*Watcher)->Queue(TelemetryLines::Line(TEXT("result"), Now, [&](TelemetryLines::FWriter& Json) {
				Json.WriteValue(TEXT("requestId"), RequestId);
				Json.WriteValue(TEXT("name"), Name);
				Json.WriteValue(TEXT("ran"), Result.bRan);
				Json.WriteValue(TEXT("message"), Result.Message);
			}));
		}
		const FString Asked = TelemetryLines::Line(TEXT("request"), Now, [&](TelemetryLines::FWriter& Json) {
			Json.WriteValue(TEXT("watcher"), WatcherId);
			Json.WriteValue(TEXT("name"), Name);
			Json.WriteObjectStart(TEXT("args"));
			for (const TPair<FString, FString>& Argument : Arguments)
			{
				Json.WriteValue(Argument.Key, Argument.Value);
			}
			Json.WriteObjectEnd();
			Json.WriteValue(TEXT("ran"), Result.bRan);
			Json.WriteValue(TEXT("message"), Result.Message);
		});
		Keep(TEXT("commands.jsonl"), Asked);
		// The one who asked has the answer; the others hear that it was asked.
		for (const TUniquePtr<FWatcher>& Watcher : Watchers)
		{
			if (Watcher->Id != WatcherId)
			{
				Watcher->Queue(Asked);
			}
		}
	}

	FTelemetryAnswer FTelemetryHub::Run(const FJsonObject& Message, const FString& Name, TMap<FString, int32>& OutArguments)
	{
		const FTelemetryCommand* Command = Commands.FindByPredicate([&](const FTelemetryCommand& Each) { return Each.Name == Name; });
		if (!Command)
		{
			return {false, TEXT("not in the command table")};
		}
		for (const FTelemetryArgument& Argument : Command->Arguments)
		{
			OutArguments.Add(Argument.Name, Argument.Default);
		}
		const TSharedPtr<FJsonObject>* Given = nullptr;
		if (Message.TryGetObjectField(TEXT("args"), Given))
		{
			for (const auto& Field : (*Given)->Values)
			{
				const FString Key(*Field.Key);
				const FTelemetryArgument* Argument = Command->Arguments.FindByPredicate([&](const FTelemetryArgument& Each) { return Each.Name == Key; });
				int32 Value = 0;
				if (!Argument || !Field.Value->TryGetNumber(Value) || Value < Argument->Min || Value > Argument->Max)
				{
					return {false, FString::Printf(TEXT("%s isn't an argument it takes, or is out of its range"), *Key)};
				}
				OutArguments[Key] = Value;
			}
		}
		return Command->Run(OutArguments);
	}

	void FTelemetryHub::Sample()
	{
		const FTelemetryReadings Readings = Read();
		Record(TEXT("metrics.jsonl"),
			TelemetryLines::Sample(Now, FrameTime > 0.0 ? Frames / FrameTime : 0.0, WorstFrame * 1000.0, Watchers.Num(), Readings));
		Frames = 0;
		FrameTime = WorstFrame = 0.0;
	}

	void FTelemetryHub::Record(const TCHAR* File, const FString& Line)
	{
		for (const TUniquePtr<FWatcher>& Watcher : Watchers)
		{
			Watcher->Queue(Line);
		}
		Keep(File, Line);
	}

	void FTelemetryHub::Keep(const TCHAR* File, const FString& Line)
	{
		const FTCHARToUTF8 Bytes(*Line);
		TArray<uint8>& Kept = Unwritten.FindOrAdd(File);
		Kept.Append(reinterpret_cast<const uint8*>(Bytes.Get()), Bytes.Length());
		Kept.Add('\n');
	}

	void FTelemetryHub::Write()
	{
		if (Unwritten.IsEmpty())
		{
			return;
		}
		Writing.Launch(TEXT("Telemetry"), [this, All = MoveTemp(Unwritten)]() mutable
		{
			for (TPair<FString, TArray<uint8>>& Each : All)
			{
				TUniquePtr<FArchive>& Writer = Files.FindOrAdd(Each.Key);
				if (!Writer)
				{
					Writer.Reset(IFileManager::Get().CreateFileWriter(*(Identity.LogsFolder / Each.Key), FILEWRITE_Append | FILEWRITE_AllowRead));
				}
				if (Writer)
				{
					Writer->Serialize(Each.Value.GetData(), Each.Value.Num());
					Writer->Flush();
				}
			}
		});
		Unwritten.Reset();
	}
}
