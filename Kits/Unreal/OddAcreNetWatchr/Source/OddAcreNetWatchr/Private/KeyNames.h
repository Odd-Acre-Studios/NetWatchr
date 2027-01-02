#pragma once

#include "CoreMinimal.h"

#if !UE_SERVER

#include "InputCoreTypes.h"

/** What keys and gamepad buttons are called in a step, the same for every engine's kit. */
namespace OddAcre::NetWatchr::KeyNames
{
	/** A key with the code Windows knows it by. */
	struct FNamedKey
	{
		FKey Key;
		uint32 Code = 0;
	};

	/** The keys in w, escape or shift+w, by what this keyboard has printed on them. Empty, with why, when one has no such name. */
	TArray<FNamedKey> Keys(const FString& Names, FString& OutProblem);

	/** A gamepad's button or trigger. Invalid, with why, when it has none of this name. */
	FKey Button(const FString& Name, FString& OutProblem);

	bool IsPadButton(const FKey& Key);

	/** The key and whether shift goes with it, to write this letter on this keyboard. False when it takes more than that. */
	bool KeyFor(TCHAR Letter, FNamedKey& OutKey, bool& bOutShift);

	/** What Windows makes of a key going down while these others are down: the letters it writes. */
	FString Written(const FNamedKey& Key, bool bShift, bool bControl, bool bAlt);

	/** The character that is printed on a key, as Windows sends it along, or 0. */
	uint32 Printed(uint32 Code);
}

#endif
