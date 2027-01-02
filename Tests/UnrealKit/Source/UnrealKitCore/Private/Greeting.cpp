#include "Greeting.h"

#include "Modules/ModuleManager.h"

IMPLEMENT_MODULE(FDefaultModuleImpl, UnrealKitCore);

FString UnrealKit::GreetingTo(const FString& Name)
{
	return TEXT("Hello ") + Name;
}
