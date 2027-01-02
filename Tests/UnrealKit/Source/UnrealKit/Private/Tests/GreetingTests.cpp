#include "Greeting.h"
#include "Misc/AutomationTest.h"

#if WITH_DEV_AUTOMATION_TESTS

static constexpr EAutomationTestFlags GreetingTest = EAutomationTestFlags::EditorContext | EAutomationTestFlags::ProductFilter;

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FGreetingTest, "UnrealKit.Greeting.IsByName", GreetingTest)
bool FGreetingTest::RunTest(const FString&)
{
	return TestEqual(TEXT("The greeting"), UnrealKit::GreetingTo(TEXT("Ann")), FString(TEXT("Hello Ann")));
}

// To see that netwatchr-cli test notices. Their names don't start with the project's, so they run only when a filter names them.
IMPLEMENT_SIMPLE_AUTOMATION_TEST(FBrokenFailsTest, "Broken.Fails", GreetingTest)
bool FBrokenFailsTest::RunTest(const FString&)
{
	return TestEqual(TEXT("The greeting"), UnrealKit::GreetingTo(TEXT("Ann")), FString(TEXT("Goodbye")));
}

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FBrokenCrashesTest, "Broken.Crashes", GreetingTest)
bool FBrokenCrashesTest::RunTest(const FString&)
{
	checkf(false, TEXT("This test crashes the editor on purpose."));
	return true;
}

#endif
