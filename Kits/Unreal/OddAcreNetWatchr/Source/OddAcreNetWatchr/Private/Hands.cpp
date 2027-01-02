#include "Hands.h"

#if !UE_SERVER

#include "Framework/Application/SlateApplication.h"
#include "GenericPlatform/GenericPlatformInputDeviceMapper.h"
#include "GenericPlatform/ICursor.h"
#include "Null/NullPlatformApplicationMisc.h"
#include "Widgets/SWindow.h"

namespace OddAcre::NetWatchr
{
	namespace
	{
		constexpr int32 MovesPerWay = 8;

		/** As Windows and Unreal's own gamepads do it (XInputInterface.cpp). */
		constexpr float DeadZones[2] = {7849.0f / 32767.0f, 8689.0f / 32767.0f};
		constexpr double FirstRepeat = 0.2;
		constexpr double NextRepeat = 0.1;

		FModifierKeysState With(const TSet<FKey>& Held)
		{
			return FModifierKeysState(Held.Contains(EKeys::LeftShift), Held.Contains(EKeys::RightShift), Held.Contains(EKeys::LeftControl), Held.Contains(EKeys::RightControl),
				Held.Contains(EKeys::LeftAlt), Held.Contains(EKeys::RightAlt), false, false, false);
		}
	}

	FHands::FHands() : At(FSlateApplication::Get().GetCursorPos().IntPoint()) {}

	FString FHands::Unfit()
	{
		return !FSlateApplication::IsInitialized() ? TEXT("this process has no screen")
			: !FNullPlatformApplicationMisc::IsUsingNullApplication() ? TEXT("this game wasn't started with -RenderOffScreen, so its mouse is the one of whoever uses this computer")
			: FString();
	}

	void FHands::Tick(float DeltaSeconds)
	{
		if (!Turning.IsZero())
		{
			Unturned += Turning * DeltaSeconds;
			const FIntPoint Way(FMath::TruncToInt32(Unturned.X), FMath::TruncToInt32(Unturned.Y));
			Unturned -= FVector2f(Way);
			Move(Way);
		}
		FeelThePad();
	}

	// Seeing and waiting

	FMotion FHands::Wait(float Seconds)
	{
		const double End = FPlatformTime::Seconds() + Seconds;
		// At least two frames, so that the game has seen it.
		co_await FNextFrame();
		co_await FNextFrame();
		while (FPlatformTime::Seconds() < End)
		{
			co_await FNextFrame();
		}
	}

	FMotion FHands::See(FString What, float Seconds)
	{
		const double End = FPlatformTime::Seconds() + Seconds;
		while (Words.Find(What).IsEmpty())
		{
			if (FPlatformTime::Seconds() >= End)
			{
				co_await FFail(TEXT("nothing on the screen says \"") + What + TEXT("\""));
			}
			co_await FNextFrame();
		}
	}

	FMotion FHands::Gone(FString What, float Seconds)
	{
		const double End = FPlatformTime::Seconds() + Seconds;
		while (!Words.Find(What).IsEmpty())
		{
			if (FPlatformTime::Seconds() >= End)
			{
				co_await FFail(TEXT("the screen still says \"") + What + TEXT("\""));
			}
			co_await FNextFrame();
		}
	}

	// The mouse

	FString FHands::Reach(const FString& What, TOptional<FVector2f>& OutAt) const
	{
		TArray<FSeen> Found = Words.Find(What);
		if (Found.IsEmpty())
		{
			return TEXT("nothing on the screen says \"") + What + TEXT("\"");
		}
		// A heading may say the same as a button. The button is meant, and when it can't be clicked, the heading is no way around that.
		if (const TArray<FSeen> Controls = Found.FilterByPredicate([&](const FSeen& Each) { return Words.IsControl(Each); }); !Controls.IsEmpty())
		{
			Found = Controls;
		}
		const TArray<FSeen> Free = Found.FilterByPredicate([&](const FSeen& Each) { return Words.InTheWay(Each).IsEmpty(); });
		if (Free.IsEmpty())
		{
			const FString Why = Words.InTheWay(Found[0]);
			if (Why == FScreenWords::TakesNoMouse)
			{
				// An interface may take the mouse only once it is over something, so what it does then decides.
				OutAt = Found[0].Middle;
			}
			return TEXT("\"") + What + TEXT("\" can't be clicked: ") + Why;
		}
		if (Free.Num() > 1)
		{
			return FString::Printf(TEXT("%d things that can be clicked say \"%s\"; click a place instead"), Free.Num(), *What);
		}
		OutAt = Free[0].Middle;
		return FString();
	}

	FMotion FHands::Click(FString What, FKey Button)
	{
		const double End = FPlatformTime::Seconds() + Patience;
		while (true)
		{
			TOptional<FVector2f> To;
			const FString Wrong = Reach(What, To);
			const bool bThere = To && FVector2f::Distance(*To, FVector2f(At)) < 1.0f;
			if (Wrong.IsEmpty() && bThere)
			{
				break;
			}
			if (To && !bThere)
			{
				// Looked for again once the mouse is there: a menu may still be sliding in, or may open something under the mouse.
				co_await Point(*To);
			}
			if (FPlatformTime::Seconds() >= End)
			{
				co_await FFail(Wrong.IsEmpty() ? TEXT("\"") + What + TEXT("\" doesn't hold still") : Wrong);
			}
			co_await FNextFrame();
		}
		if (Pressing)
		{
			Pressing();
		}
		co_await PressFor([this, Button](bool bDown) { return Press(Button, bDown); }, Moment);
	}

	FMotion FHands::ClickAt(FVector2f To, FKey Button)
	{
		co_await Point(To);
		co_await PressFor([this, Button](bool bDown) { return Press(Button, bDown); }, Moment);
	}

	FMotion FHands::Point(FVector2f To)
	{
		const FVector2f From(At);
		for (int32 i = 1; i <= MovesPerWay; ++i)
		{
			Move(FMath::Lerp(From, To, static_cast<float>(i) / MovesPerWay).IntPoint() - At);
			co_await FNextFrame();
		}
		co_await Wait(Moment);
	}

	void FHands::Move(FIntPoint Way)
	{
		if (Way == FIntPoint::ZeroValue)
		{
			return;
		}
		FSlateApplication& Slate = FSlateApplication::Get();
		if (Slate.IsUsingHighPrecisionMouseMovment())
		{
			// A game that keeps the pointer hears only how far the mouse went, and the pointer stays where it is.
			Slate.OnRawMouseMove(Way.X, Way.Y);
			return;
		}
		At += Way;
		if (const TSharedPtr<SWindow> Window = Slate.GetActiveTopLevelWindow())
		{
			const FSlateRect Edge = Window->GetRectInScreen();
			At.X = FMath::Clamp(At.X, FMath::CeilToInt32(Edge.Left), FMath::CeilToInt32(Edge.Right) - 1);
			At.Y = FMath::Clamp(At.Y, FMath::CeilToInt32(Edge.Top), FMath::CeilToInt32(Edge.Bottom) - 1);
		}
		Slate.GetPlatformCursor()->SetPosition(At.X, At.Y);
		Slate.OnMouseMove();
	}

	FString FHands::Press(const FKey& Button, bool bDown)
	{
		if (bDown && HeldButtons.Contains(Button))
		{
			return TEXT("the mouse's ") + Button.ToString() + TEXT(" is held already");
		}
		FSlateApplication& Slate = FSlateApplication::Get();
		bDown ? (void)HeldButtons.Add(Button) : (void)HeldButtons.Remove(Button);
		const FPointerEvent Event(Slate.GetUserIndexForMouse(), FSlateApplication::CursorPointerIndex, Slate.GetCursorPos(), Slate.GetLastCursorPos(), HeldButtons, Button, 0.0f, Modifiers());
		if (bDown)
		{
			const TSharedPtr<SWindow> Window = Slate.GetActiveTopLevelWindow();
			Slate.ProcessMouseButtonDownEvent(Window ? Window->GetNativeWindow() : nullptr, Event);
		}
		else
		{
			Slate.ProcessMouseButtonUpEvent(Event);
		}
		return FString();
	}

	FMotion FHands::PressFor(FGrip Grip, float Seconds)
	{
		if (const FString Wrong = Grip(true); !Wrong.IsEmpty())
		{
			co_await FFail(Wrong);
		}
		co_await Wait(Seconds);
		Grip(false);
		co_await Wait(Moment);
	}

	// The keyboard

	FModifierKeysState FHands::Modifiers() const { return With(HeldKeys); }

	FString FHands::Fingers(const TArray<KeyNames::FNamedKey>& Keys, bool bDown)
	{
		if (const KeyNames::FNamedKey* Held = bDown ? Keys.FindByPredicate([this](const KeyNames::FNamedKey& Each) { return HeldKeys.Contains(Each.Key); }) : nullptr)
		{
			return TEXT("the key ") + Held->Key.ToString() + TEXT(" is held already");
		}
		FSlateApplication& Slate = FSlateApplication::Get();
		for (const KeyNames::FNamedKey& Each : Keys)
		{
			bDown ? (void)HeldKeys.Add(Each.Key) : (void)HeldKeys.Remove(Each.Key);
			const FModifierKeysState With = Modifiers();
			const FKeyEvent Event(Each.Key, With, Slate.GetUserIndexForKeyboard(), false, KeyNames::Printed(Each.Code), Each.Code);
			if (!bDown)
			{
				Slate.ProcessKeyUpEvent(Event);
				continue;
			}
			Slate.ProcessKeyDownEvent(Event);
			// Windows sends the letter a key writes as well, whoever listens.
			for (const TCHAR Letter : KeyNames::Written(Each, With.IsShiftDown(), With.IsControlDown(), With.IsAltDown()))
			{
				Slate.ProcessKeyCharEvent(FCharacterEvent(Letter, With, Slate.GetUserIndexForKeyboard(), false));
			}
		}
		return FString();
	}

	FHands::FGrip FHands::KeyGrip(const FString& Names, FString& OutProblem)
	{
		return [this, Keys = KeyNames::Keys(Names, OutProblem)](bool bDown) { return Fingers(Keys, bDown); };
	}

	FMotion FHands::Key(FString Names, float Seconds)
	{
		FString Wrong;
		const FGrip Grip = KeyGrip(Names, Wrong);
		if (!Wrong.IsEmpty())
		{
			co_await FFail(Wrong);
		}
		co_await PressFor(Grip, Seconds);
	}

	FMotion FHands::Type(FString Text)
	{
		if (!Words.IsWriting())
		{
			co_await FFail(TEXT("no text field has the focus, so the letters would go nowhere: click on one first"));
		}
		constexpr float BetweenLetters = 0.02f;
		for (const TCHAR Letter : Text)
		{
			KeyNames::FNamedKey Key;
			bool bShift = false;
			if (KeyNames::KeyFor(Letter, Key, bShift))
			{
				TArray<KeyNames::FNamedKey> Keys = {Key};
				if (bShift && !HeldKeys.Contains(EKeys::LeftShift))
				{
					Keys.Insert({EKeys::LeftShift, 0xA0}, 0);
				}
				if (const FString Wrong = Fingers(Keys, true); !Wrong.IsEmpty())
				{
					co_await FFail(Wrong);
				}
				Fingers(Keys, false);
			}
			else
			{
				// Not on this keyboard, so it comes as it does from one that has it: as a letter.
				FSlateApplication::Get().ProcessKeyCharEvent(FCharacterEvent(Letter, Modifiers(), FSlateApplication::Get().GetUserIndexForKeyboard(), false));
			}
			co_await Wait(BetweenLetters);
		}
		co_await Wait(Moment);
	}

	// The gamepad

	FHands::FGrip FHands::PadGrip(const FKey& Button)
	{
		return [this, Button](bool bDown) {
			FPadButton& Mine = PadButtons.FindOrAdd(Button);
			if (bDown && Mine.bDown)
			{
				return TEXT("the gamepad's ") + Button.ToString() + TEXT(" is held already");
			}
			Mine.bDown = bDown;
			return FString();
		};
	}

	FHands::FGrip FHands::StickGrip(bool bLeft, FVector2f Tilt)
	{
		return [this, bLeft, Tilt](bool bDown) {
			Sticks[bLeft ? 0 : 1] = bDown ? Tilt : FVector2f::ZeroVector;
			return FString();
		};
	}

	void FHands::FeelThePad()
	{
		const IPlatformInputDeviceMapper& Mapper = IPlatformInputDeviceMapper::Get();
		const FPlatformUserId User = Mapper.GetPrimaryPlatformUser();
		const FInputDeviceId Device = Mapper.GetDefaultInputDevice();
		FSlateApplication& Slate = FSlateApplication::Get();
		static const FKey Axes[2][2] = {{EKeys::Gamepad_LeftX, EKeys::Gamepad_LeftY}, {EKeys::Gamepad_RightX, EKeys::Gamepad_RightY}};
		static const FKey Edges[2][4] = {{EKeys::Gamepad_LeftStick_Right, EKeys::Gamepad_LeftStick_Left, EKeys::Gamepad_LeftStick_Up, EKeys::Gamepad_LeftStick_Down},
			{EKeys::Gamepad_RightStick_Right, EKeys::Gamepad_RightStick_Left, EKeys::Gamepad_RightStick_Up, EKeys::Gamepad_RightStick_Down}};
		for (int32 Side = 0; Side < 2; ++Side)
		{
			for (int32 Axis = 0; Axis < 2; ++Axis)
			{
				const float Value = Sticks[Side][Axis];
				float& Said = SaidSticks[Side][Axis];
				// A device says it again each frame while it is out of its middle, and once when it is back.
				if (Value != Said || FMath::Abs(Value) > DeadZones[Side])
				{
					Slate.OnControllerAnalog(Axes[Side][Axis].GetFName(), User, Device, Value);
					Said = Value;
				}
				for (int32 Way = 0; Way < 2; ++Way)
				{
					const bool bOver = (Way == 0 ? Value : -Value) > DeadZones[Side];
					if (const FKey& Edge = Edges[Side][Axis * 2 + Way]; bOver || PadButtons.Contains(Edge))
					{
						PadButtons.FindOrAdd(Edge).bDown = bOver;
					}
				}
			}
		}
		const double Now = FPlatformTime::Seconds();
		// What one of them does may press others: a copy of the names.
		TArray<FKey> Known;
		PadButtons.GetKeys(Known);
		for (const FKey& Button : Known)
		{
			FPadButton& Mine = PadButtons[Button];
			const bool bLeft = Button == EKeys::Gamepad_LeftTrigger;
			if (const bool bTrigger = bLeft || Button == EKeys::Gamepad_RightTrigger; bTrigger && (Mine.bDown || Mine.bSaid))
			{
				Slate.OnControllerAnalog(bLeft ? FGamepadKeyNames::LeftTriggerAnalog : FGamepadKeyNames::RightTriggerAnalog, User, Device, Mine.bDown ? 1.0f : 0.0f);
			}
			if (Mine.bDown != Mine.bSaid)
			{
				Mine.bSaid = Mine.bDown;
				Mine.Repeat = Now + FirstRepeat;
				Mine.bDown ? Slate.OnControllerButtonPressed(Button.GetFName(), User, Device, false) : Slate.OnControllerButtonReleased(Button.GetFName(), User, Device, false);
			}
			else if (Mine.bDown && Now >= Mine.Repeat)
			{
				Mine.Repeat = Now + NextRepeat;
				Slate.OnControllerButtonPressed(Button.GetFName(), User, Device, true);
			}
		}
	}

	FMotion FHands::Pad(FString Name, float Seconds)
	{
		FString Wrong;
		const FKey Button = KeyNames::Button(Name, Wrong);
		if (!Wrong.IsEmpty())
		{
			co_await FFail(Wrong);
		}
		co_await PressFor(PadGrip(Button), Seconds);
	}

	FMotion FHands::Stick(bool bLeft, FVector2f Tilt, float Seconds) { co_await PressFor(StickGrip(bLeft, Tilt), Seconds); }
}

#endif
