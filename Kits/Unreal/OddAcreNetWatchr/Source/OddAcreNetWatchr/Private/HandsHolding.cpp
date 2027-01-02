#include "Hands.h"

#if !UE_SERVER

#include "Engine/Engine.h"
#include "Engine/World.h"
#include "EnhancedActionKeyMapping.h"
#include "EnhancedPlayerInput.h"
#include "GameFramework/PlayerController.h"
#include "GenericPlatform/GenericApplication.h"
#include "InputAction.h"
#include "InputModifiers.h"

/** What the hands hold on to while they do other things, the mouse that turns a camera, and actions by the game's own names. */
namespace OddAcre::NetWatchr
{
	namespace
	{
		UEnhancedPlayerInput* PlayerInput()
		{
			for (const FWorldContext& Context : GEngine->GetWorldContexts())
			{
				const APlayerController* Player = Context.World() && Context.World()->IsGameWorld() ? Context.World()->GetFirstPlayerController() : nullptr;
				if (Player && Player->PlayerInput)
				{
					return Cast<UEnhancedPlayerInput>(Player->PlayerInput);
				}
			}
			return nullptr;
		}

		FString NameOf(const UInputAction* Action)
		{
			FString Name = Action->GetName();
			Name.RemoveFromStart(TEXT("IA_"));
			return Name;
		}

		/** What the action hears when this key goes all the way, as far as the key's own settings turn it around. */
		FVector Heard(const UEnhancedPlayerInput* Input, const FEnhancedActionKeyMapping& Mapping, const FVector& Raw)
		{
			FInputActionValue Value(EInputActionValueType::Axis3D, Raw);
			for (const UInputModifier* Modifier : Mapping.Modifiers)
			{
				if (Modifier && (Modifier->IsA<UInputModifierNegate>() || Modifier->IsA<UInputModifierSwizzleAxis>() || Modifier->IsA<UInputModifierScalar>()))
				{
					Value = Modifier->ModifyRaw(Input, Value, 0.0f);
				}
			}
			return Value.Get<FVector>();
		}

		/** The parts an action has, and the way each goes. */
		TArray<TPair<FString, FVector>> Parts(const UInputAction* Action)
		{
			switch (Action->ValueType)
			{
				case EInputActionValueType::Axis1D:
					return {{TEXT("positive"), FVector::ForwardVector}, {TEXT("negative"), FVector::BackwardVector}};
				case EInputActionValueType::Axis2D:
				case EInputActionValueType::Axis3D:
					return {{TEXT("up"), FVector::RightVector}, {TEXT("down"), FVector::LeftVector}, {TEXT("left"), FVector::BackwardVector}, {TEXT("right"), FVector::ForwardVector}};
				default:
					return {};
			}
		}
	}

	FMotion FHands::Hold(FString What, FGrip Grip)
	{
		if (Holding.Contains(What))
		{
			co_await FFail(TEXT("\"") + What + TEXT("\" is held already"));
		}
		if (const FString Wrong = Grip(true); !Wrong.IsEmpty())
		{
			co_await FFail(Wrong);
		}
		Holding.Add(What, Grip);
		co_await Wait(Moment);
	}

	FMotion FHands::HoldKey(FString Names)
	{
		FString Wrong;
		const FGrip Grip = KeyGrip(Names, Wrong);
		if (!Wrong.IsEmpty())
		{
			co_await FFail(Wrong);
		}
		co_await Hold(TEXT("key ") + Names, Grip);
	}

	FMotion FHands::HoldPad(FString Name)
	{
		FString Wrong;
		const FKey Button = KeyNames::Button(Name, Wrong);
		if (!Wrong.IsEmpty())
		{
			co_await FFail(Wrong);
		}
		co_await Hold(TEXT("pad ") + Name, PadGrip(Button));
	}

	FMotion FHands::HoldStick(bool bLeft, FVector2f Tilt)
	{
		const FString What = bLeft ? TEXT("stick left") : TEXT("stick right");
		Holding.Remove(What);
		co_await Hold(What, StickGrip(bLeft, Tilt));
	}

	FMotion FHands::HoldMouse(FKey Button)
	{
		const TCHAR* Name = Button == EKeys::RightMouseButton ? TEXT("right") : Button == EKeys::MiddleMouseButton ? TEXT("middle") : TEXT("left");
		co_await Hold(FString(TEXT("mouse ")) + Name, [this, Button](bool bDown) { return Press(Button, bDown); });
	}

	FMotion FHands::HoldTurn(FVector2f Speed)
	{
		Holding.Remove(TEXT("turn"));
		co_await Hold(TEXT("turn"), [this, Speed](bool bDown) {
			Turning = bDown ? Speed : FVector2f::ZeroVector;
			return FString();
		});
	}

	FMotion FHands::Turn(FVector2f Speed, float Seconds)
	{
		Turning = Speed;
		co_await Wait(Seconds);
		Turning = FVector2f::ZeroVector;
		co_await Wait(Moment);
	}

	FMotion FHands::Action(FString Name, bool bOnPad, float Seconds)
	{
		FString Wrong;
		const FGrip Grip = ActionGrip(Name, bOnPad, Wrong);
		if (!Wrong.IsEmpty())
		{
			co_await FFail(Wrong);
		}
		co_await PressFor(Grip, Seconds);
	}

	FMotion FHands::HoldAction(FString Name, bool bOnPad)
	{
		FString Wrong;
		const FGrip Grip = ActionGrip(Name, bOnPad, Wrong);
		if (!Wrong.IsEmpty())
		{
			co_await FFail(Wrong);
		}
		co_await Hold(TEXT("action ") + Name, Grip);
	}

	FMotion FHands::LetGo(FString What)
	{
		TArray<FString> Held;
		Holding.GetKeys(Held);
		if (!What.IsEmpty() && !Holding.Contains(What))
		{
			co_await FFail(TEXT("\"") + What + TEXT("\" isn't held") + (Held.IsEmpty() ? FString(TEXT(", and nothing else is")) : TEXT("; held now: ") + FString::Join(Held, TEXT(", "))));
		}
		for (const FString& Each : What.IsEmpty() ? Held : TArray<FString>{What})
		{
			Holding.FindAndRemoveChecked(Each)(false);
		}
		co_await Wait(Moment);
	}

	FHands::FGrip FHands::GripOf(const FKey& Key, FVector2f Way)
	{
		if (Key == EKeys::Gamepad_Left2D || Key == EKeys::Gamepad_LeftX || Key == EKeys::Gamepad_LeftY)
		{
			return StickGrip(true, Way);
		}
		if (Key == EKeys::Gamepad_Right2D || Key == EKeys::Gamepad_RightX || Key == EKeys::Gamepad_RightY)
		{
			return StickGrip(false, Way);
		}
		if (Key == EKeys::Gamepad_LeftTriggerAxis || Key == EKeys::Gamepad_RightTriggerAxis)
		{
			return PadGrip(Key == EKeys::Gamepad_LeftTriggerAxis ? EKeys::Gamepad_LeftTrigger : EKeys::Gamepad_RightTrigger);
		}
		if (KeyNames::IsPadButton(Key))
		{
			return PadGrip(Key);
		}
		if (Key.IsMouseButton() && Key.IsDigital())
		{
			return [this, Key](bool bDown) { return Press(Key, bDown); };
		}
		const uint32* Code = nullptr;
		const uint32* Character = nullptr;
		FInputKeyManager::Get().GetCodesFromKey(Key, Code, Character);
		if (!Code && !Character)
		{
			return nullptr;
		}
		// Windows' codes of letters and digits are the characters themselves.
		const TArray<KeyNames::FNamedKey> Keys = {{Key, Code ? *Code : *Character}};
		return [this, Keys](bool bDown) { return Fingers(Keys, bDown); };
	}

	FHands::FGrip FHands::ActionGrip(const FString& Name, bool bOnPad, FString& OutProblem)
	{
		FString Plain = Name;
		FString Part;
		Name.Split(TEXT(":"), &Plain, &Part);
		const UEnhancedPlayerInput* Input = PlayerInput();
		if (!Input)
		{
			OutProblem = TEXT("nobody is in the game yet, or it doesn't use Enhanced Input, so it has no actions");
			return nullptr;
		}
		const TConstArrayView<const FEnhancedActionKeyMapping> Mappings = Input->GetEnhancedActionMappingsView();
		TSet<FString> Names;
		TSet<FString> Ways;
		bool bKnown = false;
		for (const FEnhancedActionKeyMapping& Mapping : Mappings)
		{
			if (!Mapping.Action)
			{
				continue;
			}
			const FString Own = NameOf(Mapping.Action);
			Names.Add(Own);
			if (Own != Plain && Mapping.Action->GetName() != Plain)
			{
				continue;
			}
			bKnown = true;
			const TArray<TPair<FString, FVector>> All = Parts(Mapping.Action);
			for (const TPair<FString, FVector>& Each : All)
			{
				Ways.Add(Plain + TEXT(":") + Each.Key);
			}
			const TPair<FString, FVector>* Wanted = All.FindByPredicate([&](const TPair<FString, FVector>& Each) { return Each.Key == Part; });
			if (Mapping.Key.IsGamepadKey() != bOnPad || (Part.IsEmpty() ? Mapping.Action->ValueType != EInputActionValueType::Boolean : !Wanted))
			{
				continue;
			}
			// A key goes one way only, a stick any.
			TArray<FVector, TInlineAllocator<4>> Raws = {FVector::ForwardVector};
			if (Mapping.Key.IsAxis1D() || Mapping.Key.IsAxis2D())
			{
				Raws.Add(FVector::BackwardVector);
			}
			if (Mapping.Key.IsAxis2D())
			{
				Raws.Append({FVector::RightVector, FVector::LeftVector});
			}
			for (const FVector& Raw : Raws)
			{
				if (!Wanted || FVector::DotProduct(Heard(Input, Mapping, Raw), Wanted->Value) > 0.0)
				{
					const bool bUpright = Mapping.Key == EKeys::Gamepad_LeftY || Mapping.Key == EKeys::Gamepad_RightY;
					if (FGrip Grip = GripOf(Mapping.Key, bUpright ? FVector2f(0.0f, Raw.X) : FVector2f(Raw.X, Raw.Y)))
					{
						return Grip;
					}
				}
			}
		}
		if (!bKnown)
		{
			TArray<FString> Sorted = Names.Array();
			Sorted.Sort();
			OutProblem = FString::Printf(TEXT("the game listens to no action \"%s\" now; it listens to %s"), *Plain, Sorted.IsEmpty() ? TEXT("none") : *FString::Join(Sorted, TEXT(", ")));
			return nullptr;
		}
		OutProblem = FString::Printf(TEXT("the action \"%s\" is on nothing that can be pressed on the %s"), *Name, bOnPad ? TEXT("gamepad") : TEXT("keyboard or mouse"))
			+ (Part.IsEmpty() && !Ways.IsEmpty() ? TEXT("; it has ") + FString::Join(Ways.Array(), TEXT(", ")) : FString());
		return nullptr;
	}
}

#endif
