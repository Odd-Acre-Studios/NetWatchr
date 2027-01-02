#include "KeyNames.h"

#if !UE_SERVER

#if PLATFORM_WINDOWS
#include "Windows/AllowWindowsPlatformTypes.h"
#include "Windows/HideWindowsPlatformTypes.h"
#endif

namespace OddAcre::NetWatchr::KeyNames
{
	namespace
	{
		const TArray<TPair<FString, FNamedKey>>& Named()
		{
			static const TArray<TPair<FString, FNamedKey>> All = {
				{TEXT("backspace"), FNamedKey{EKeys::BackSpace, 0x08}}, {TEXT("tab"), FNamedKey{EKeys::Tab, 0x09}}, {TEXT("enter"), FNamedKey{EKeys::Enter, 0x0D}},
				{TEXT("shift"), FNamedKey{EKeys::LeftShift, 0xA0}}, {TEXT("ctrl"), FNamedKey{EKeys::LeftControl, 0xA2}}, {TEXT("alt"), FNamedKey{EKeys::LeftAlt, 0xA4}},
				{TEXT("escape"), FNamedKey{EKeys::Escape, 0x1B}}, {TEXT("space"), FNamedKey{EKeys::SpaceBar, 0x20}},
				{TEXT("page-up"), FNamedKey{EKeys::PageUp, 0x21}}, {TEXT("page-down"), FNamedKey{EKeys::PageDown, 0x22}}, {TEXT("end"), FNamedKey{EKeys::End, 0x23}}, {TEXT("home"), FNamedKey{EKeys::Home, 0x24}},
				{TEXT("left"), FNamedKey{EKeys::Left, 0x25}}, {TEXT("up"), FNamedKey{EKeys::Up, 0x26}}, {TEXT("right"), FNamedKey{EKeys::Right, 0x27}}, {TEXT("down"), FNamedKey{EKeys::Down, 0x28}},
				{TEXT("insert"), FNamedKey{EKeys::Insert, 0x2D}}, {TEXT("delete"), FNamedKey{EKeys::Delete, 0x2E}},
				{TEXT("f1"), FNamedKey{EKeys::F1, 0x70}}, {TEXT("f2"), FNamedKey{EKeys::F2, 0x71}}, {TEXT("f3"), FNamedKey{EKeys::F3, 0x72}}, {TEXT("f4"), FNamedKey{EKeys::F4, 0x73}},
				{TEXT("f5"), FNamedKey{EKeys::F5, 0x74}}, {TEXT("f6"), FNamedKey{EKeys::F6, 0x75}}, {TEXT("f7"), FNamedKey{EKeys::F7, 0x76}}, {TEXT("f8"), FNamedKey{EKeys::F8, 0x77}},
				{TEXT("f9"), FNamedKey{EKeys::F9, 0x78}}, {TEXT("f10"), FNamedKey{EKeys::F10, 0x79}}, {TEXT("f11"), FNamedKey{EKeys::F11, 0x7A}}, {TEXT("f12"), FNamedKey{EKeys::F12, 0x7B}},
			};
			return All;
		}

		const TArray<TPair<FString, FKey>>& Buttons()
		{
			static const TArray<TPair<FString, FKey>> All = {
				{TEXT("a"), EKeys::Gamepad_FaceButton_Bottom}, {TEXT("b"), EKeys::Gamepad_FaceButton_Right}, {TEXT("x"), EKeys::Gamepad_FaceButton_Left},
				{TEXT("y"), EKeys::Gamepad_FaceButton_Top}, {TEXT("up"), EKeys::Gamepad_DPad_Up}, {TEXT("down"), EKeys::Gamepad_DPad_Down},
				{TEXT("left"), EKeys::Gamepad_DPad_Left}, {TEXT("right"), EKeys::Gamepad_DPad_Right}, {TEXT("lb"), EKeys::Gamepad_LeftShoulder},
				{TEXT("rb"), EKeys::Gamepad_RightShoulder}, {TEXT("ls"), EKeys::Gamepad_LeftThumbstick}, {TEXT("rs"), EKeys::Gamepad_RightThumbstick},
				{TEXT("lt"), EKeys::Gamepad_LeftTrigger}, {TEXT("rt"), EKeys::Gamepad_RightTrigger}, {TEXT("menu"), EKeys::Gamepad_Special_Right},
				{TEXT("view"), EKeys::Gamepad_Special_Left},
			};
			return All;
		}

		template <typename ValueType>
		FString NamesOf(const TArray<TPair<FString, ValueType>>& All)
		{
			return FString::JoinBy(All, TEXT(", "), [](const TPair<FString, ValueType>& Each) { return Each.Key; });
		}

		template <typename ValueType>
		const ValueType* Find(const TArray<TPair<FString, ValueType>>& All, const FString& Name)
		{
			const TPair<FString, ValueType>* Found = All.FindByPredicate([&](const TPair<FString, ValueType>& Each) { return Each.Key.Equals(Name, ESearchCase::IgnoreCase); });
			return Found ? &Found->Value : nullptr;
		}
	}

	TArray<FNamedKey> Keys(const FString& Names, FString& OutProblem)
	{
		TArray<FString> Parts;
		if (Names == TEXT("+"))
		{
			Parts.Add(Names);
		}
		else
		{
			Names.ParseIntoArray(Parts, TEXT("+"), false);
		}
		TArray<FNamedKey> Found;
		for (const FString& Name : Parts)
		{
			FNamedKey Key;
			bool bShift = false;
			if (const FNamedKey* Known = Find(Named(), Name))
			{
				Found.Add(*Known);
			}
			else if (Name.Len() == 1 && KeyFor(FChar::ToLower(Name[0]), Key, bShift))
			{
				Found.Add(Key);
			}
			else
			{
				OutProblem = FString::Printf(TEXT("no key is called \"%s\"; a key is one character or one of %s"), *Name, *NamesOf(Named()));
				return {};
			}
		}
		return Found;
	}

	FKey Button(const FString& Name, FString& OutProblem)
	{
		if (const FKey* Known = Find(Buttons(), Name))
		{
			return *Known;
		}
		OutProblem = FString::Printf(TEXT("a gamepad has no button \"%s\"; it has %s"), *Name, *NamesOf(Buttons()));
		return EKeys::Invalid;
	}

	bool IsPadButton(const FKey& Key)
	{
		return Buttons().ContainsByPredicate([&](const TPair<FString, FKey>& Each) { return Each.Value == Key; });
	}

#if PLATFORM_WINDOWS

	bool KeyFor(TCHAR Letter, FNamedKey& OutKey, bool& bOutShift)
	{
		const int16 Scan = ::VkKeyScanW(Letter);
		if (Scan == -1 || (Scan >> 8) > 1)
		{
			return false;
		}
		const uint32 Code = Scan & 0xFF;
		OutKey = {FInputKeyManager::Get().GetKeyFromCodes(Code, Printed(Code)), Code};
		bOutShift = (Scan >> 8) == 1;
		return OutKey.Key.IsValid();
	}

	FString Written(const FNamedKey& Key, bool bShift, bool bControl, bool bAlt)
	{
		if (bAlt)
		{
			return FString();
		}
		uint8 Down[256] = {};
		Down[VK_SHIFT] = bShift ? 0x80 : 0;
		Down[VK_CONTROL] = bControl ? 0x80 : 0;
		WCHAR Letters[8] = {};
		// Otherwise a key with an accent would still be waiting in this thread for the next one.
		constexpr uint32 LeaveTheKeyboardAlone = 1 << 2;
		const int32 Count = ::ToUnicode(Key.Code, ::MapVirtualKeyW(Key.Code, MAPVK_VK_TO_VSC), Down, Letters, UE_ARRAY_COUNT(Letters), LeaveTheKeyboardAlone);
		return Count > 0 ? FString::ConstructFromPtrSize(Letters, Count) : FString();
	}

	uint32 Printed(uint32 Code) { return ::MapVirtualKeyW(Code, MAPVK_VK_TO_CHAR); }

#else

	bool KeyFor(TCHAR, FNamedKey&, bool&) { return false; }
	FString Written(const FNamedKey&, bool, bool, bool) { return FString(); }
	uint32 Printed(uint32) { return 0; }

#endif
}

#endif
