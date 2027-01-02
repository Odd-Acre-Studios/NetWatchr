#pragma once

#include "CoreMinimal.h"

#if !UE_SERVER

#include "Hands.h"

/** What NetWatchr can ask the hands for, by name, with everything as text. The same names in every engine's kit. */
namespace OddAcre::NetWatchr::KitSteps
{
	/** All there are, a picture too, which the kit takes itself. */
	const TArray<FString>& Names();

	FMotion Start(FHands& Hands, FString Name, TMap<FString, FString> Values);
}

#endif
