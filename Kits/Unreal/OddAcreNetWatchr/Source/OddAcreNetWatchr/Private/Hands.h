#pragma once

#include "CoreMinimal.h"

#if !UE_SERVER

#include "InputCoreTypes.h"
#include "KeyNames.h"
#include "Motion.h"
#include "Words.h"

class FModifierKeysState;

namespace OddAcre::NetWatchr
{
	/**
	 * A player's hands: they move a mouse, press its buttons and the keys, and hold a gamepad. Everything they do enters the game where
	 * Windows would hand it over, so it goes through the game's bindings, its interface and whatever lies in the way, and fails when it would for a player.
	 * The devices exist only inside a game that is drawn off the screen (-RenderOffScreen): in any other the mouse is the one of whoever uses this computer.
	 * Places are in pixels from the top left of the screen.
	 */
	class FHands
	{
	public:
		static constexpr float Moment = 0.05f;

		/** How long a control gets to appear, or to come out from under another, before a click on it fails. */
		static constexpr double Patience = 5.0;

		FHands();
		UE_NONCOPYABLE(FHands);

		/** Why there can be no hands in this process, or empty. */
		static FString Unfit();

		/** What the devices say by themselves each frame: a stick that is held, a mouse that keeps moving. */
		void Tick(float DeltaSeconds);

		const FScreenWords& Screen() const { return Words; }

		FMotion See(FString What, float Seconds);
		FMotion Gone(FString What, float Seconds);
		FMotion Click(FString What, FKey Button);
		FMotion ClickAt(FVector2f At, FKey Button);
		FMotion Point(FVector2f To);
		FMotion Key(FString Names, float Seconds);
		FMotion Type(FString Text);
		FMotion Pad(FString Name, float Seconds);
		FMotion Stick(bool bLeft, FVector2f Tilt, float Seconds);

		/** The mouse moves at so many pixels a second, across and down, without a place to go to: for a game that keeps the pointer. */
		FMotion Turn(FVector2f Speed, float Seconds);

		/** Presses an action by the name it has in the game, on whatever it is set to now; move:up is one direction of one that has several. */
		FMotion Action(FString Name, bool bOnPad, float Seconds);

		FMotion HoldKey(FString Names);
		FMotion HoldPad(FString Name);
		FMotion HoldStick(bool bLeft, FVector2f Tilt);
		FMotion HoldMouse(FKey Button);
		FMotion HoldTurn(FVector2f Speed);
		FMotion HoldAction(FString Name, bool bOnPad);

		/** Lets go of one thing (key w, stick left, turn), or of everything when it is empty. */
		FMotion LetGo(FString What);

		/** Told when the mouse is on the words and about to press: what changes from here on, the click did. */
		TFunction<void()> Pressing;

	private:
		/** Presses or lets go, and says why it couldn't. */
		using FGrip = TFunction<FString(bool bDown)>;

		struct FPadButton
		{
			bool bDown = false;
			bool bSaid = false;
			double Repeat = 0.0;
		};

		FMotion Wait(float Seconds);
		FMotion PressFor(FGrip Grip, float Seconds);
		FMotion Hold(FString What, FGrip Grip);
		/** Why the mouse can't click it, or empty. OutAt is where to go for it, if anywhere: also for words that take no mouse yet. */
		FString Reach(const FString& What, TOptional<FVector2f>& OutAt) const;
		void Move(FIntPoint Way);
		FString Press(const FKey& Button, bool bDown);
		FString Fingers(const TArray<KeyNames::FNamedKey>& Keys, bool bDown);
		FModifierKeysState Modifiers() const;
		FGrip KeyGrip(const FString& Names, FString& OutProblem);
		FGrip PadGrip(const FKey& Button);
		FGrip StickGrip(bool bLeft, FVector2f Tilt);
		FGrip ActionGrip(const FString& Name, bool bOnPad, FString& OutProblem);
		FGrip GripOf(const FKey& Key, FVector2f Way);
		void FeelThePad();

		FScreenWords Words;
		FIntPoint At = FIntPoint::ZeroValue;
		TSet<FKey> HeldKeys;
		TSet<FKey> HeldButtons;
		TMap<FString, FGrip> Holding;
		FVector2f Turning = FVector2f::ZeroVector;
		FVector2f Unturned = FVector2f::ZeroVector;
		FVector2f Sticks[2] = {FVector2f::ZeroVector, FVector2f::ZeroVector};
		FVector2f SaidSticks[2] = {FVector2f::ZeroVector, FVector2f::ZeroVector};
		TMap<FKey, FPadButton> PadButtons;
	};
}

#endif
