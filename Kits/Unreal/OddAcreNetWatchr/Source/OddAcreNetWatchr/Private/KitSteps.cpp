#include "KitSteps.h"

#if !UE_SERVER

#include "Engine/Engine.h"
#include "Engine/GameViewportClient.h"
#include "Widgets/SWindow.h"

namespace OddAcre::NetWatchr::KitSteps
{
	namespace
	{
		/** A step's values, and the first thing that is wrong with them. */
		struct FValues
		{
			const TMap<FString, FString>& Given;
			FString Wrong;

			FString Text(const TCHAR* Name)
			{
				if (const FString* Found = Given.Find(Name))
				{
					return *Found;
				}
				Blame(FString(TEXT("the step has no ")) + Name);
				return FString();
			}

			int32 Number(const TCHAR* Name, int32 Otherwise)
			{
				const FString* Found = Given.Find(Name);
				int32 Value = Otherwise;
				if (Found && !LexTryParseString(Value, **Found))
				{
					Blame(FString(Name) + TEXT(" must be a whole number"));
				}
				return Value;
			}

			float Seconds(int32 Otherwise) { return Number(TEXT("ms"), Otherwise) / 1000.0f; }

			FKey Button()
			{
				const FString Name = Given.FindRef(TEXT("button"));
				if (!Name.IsEmpty() && Name != TEXT("left") && Name != TEXT("right") && Name != TEXT("middle"))
				{
					Blame(TEXT("a mouse has no button \"") + Name + TEXT("\""));
				}
				return Name == TEXT("right") ? EKeys::RightMouseButton : Name == TEXT("middle") ? EKeys::MiddleMouseButton : EKeys::LeftMouseButton;
			}

			/** A place is in thousandths of the picture, from its top left, so that it means the same at every size. */
			FVector2f Place()
			{
				const TSharedPtr<SWindow> Window = GEngine->GameViewport ? GEngine->GameViewport->GetWindow() : nullptr;
				if (!Window)
				{
					Blame(TEXT("the game has no screen yet"));
					return FVector2f::ZeroVector;
				}
				const FSlateRect Edge = Window->GetClientRectInScreen();
				const FVector2f Size(Edge.GetSize());
				return FVector2f(Edge.Left, Edge.Top)
					+ FVector2f(FMath::Min(Size.X * Number(TEXT("x"), 0) / 1000.0f, Size.X - 1.0f), FMath::Min(Size.Y * Number(TEXT("y"), 0) / 1000.0f, Size.Y - 1.0f));
			}

			FVector2f Across() { return FVector2f(Number(TEXT("x"), 0), Number(TEXT("y"), 0)); }
			FVector2f Tilt() { return Across() / 100.0f; }
			bool IsLeft() { return Text(TEXT("stick")) != TEXT("right"); }
			bool IsOnPad() const { return Given.FindRef(TEXT("on")) == TEXT("pad"); }

			void Blame(const FString& Why) { Wrong = Wrong.IsEmpty() ? Why : Wrong; }
		};

		TOptional<FMotion> Hold(FHands& Hands, FValues& Values)
		{
			const FString What = Values.Text(TEXT("what"));
			if (What == TEXT("key")) { return Hands.HoldKey(Values.Text(TEXT("key"))); }
			if (What == TEXT("pad")) { return Hands.HoldPad(Values.Text(TEXT("button"))); }
			if (What == TEXT("stick")) { return Hands.HoldStick(Values.IsLeft(), Values.Tilt()); }
			if (What == TEXT("mouse")) { return Hands.HoldMouse(Values.Button()); }
			if (What == TEXT("turn")) { return Hands.HoldTurn(Values.Across()); }
			if (What == TEXT("action")) { return Hands.HoldAction(Values.Text(TEXT("action")), Values.IsOnPad()); }
			Values.Blame(TEXT("nobody can hold a \"") + What + TEXT("\""));
			return {};
		}

		TOptional<FMotion> Find(FHands& Hands, const FString& Name, FValues& Values)
		{
			if (Name == TEXT("click")) { return Values.Given.Contains(TEXT("words")) ? Hands.Click(Values.Text(TEXT("words")), Values.Button()) : Hands.ClickAt(Values.Place(), Values.Button()); }
			if (Name == TEXT("point")) { return Hands.Point(Values.Place()); }
			if (Name == TEXT("key")) { return Hands.Key(Values.Text(TEXT("key")), Values.Seconds(50)); }
			if (Name == TEXT("type")) { return Hands.Type(Values.Text(TEXT("text"))); }
			if (Name == TEXT("pad")) { return Hands.Pad(Values.Text(TEXT("button")), Values.Seconds(50)); }
			if (Name == TEXT("stick")) { return Hands.Stick(Values.IsLeft(), Values.Tilt(), Values.Seconds(500)); }
			if (Name == TEXT("turn")) { return Hands.Turn(Values.Across(), Values.Seconds(500)); }
			if (Name == TEXT("press")) { return Hands.Action(Values.Text(TEXT("action")), Values.IsOnPad(), Values.Seconds(50)); }
			if (Name == TEXT("hold")) { return Hold(Hands, Values); }
			if (Name == TEXT("let-go")) { return Hands.LetGo(Values.Given.FindRef(TEXT("what"))); }
			if (Name == TEXT("see")) { return Hands.See(Values.Text(TEXT("words")), Values.Seconds(20000)); }
			if (Name == TEXT("gone")) { return Hands.Gone(Values.Text(TEXT("words")), Values.Seconds(20000)); }
			Values.Blame(TEXT("this kit can't do \"") + Name + TEXT("\""));
			return {};
		}
	}

	const TArray<FString>& Names()
	{
		static const TArray<FString> All = {TEXT("click"), TEXT("point"), TEXT("key"), TEXT("type"), TEXT("pad"), TEXT("stick"), TEXT("see"), TEXT("gone"), TEXT("shot"), TEXT("turn"),
			TEXT("press"), TEXT("hold"), TEXT("let-go")};
		return All;
	}

	FMotion Start(FHands& Hands, FString Name, TMap<FString, FString> Given)
	{
		FValues Values{Given};
		// Nothing of a motion happens before somebody waits for it, so a value that is wrong is found first.
		TOptional<FMotion> Step = Find(Hands, Name, Values);
		if (!Values.Wrong.IsEmpty())
		{
			co_await FFail(Values.Wrong);
		}
		co_await *Step;
	}
}

#endif
