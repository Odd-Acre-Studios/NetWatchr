#pragma once

#include "CoreMinimal.h"

#if !UE_SERVER

#include "Layout/Clipping.h"
#include "Rendering/SlateRenderTransform.h"

class SWidget;
class SWindow;
class FPaintArgs;
class FSlateRect;
class FSlateWindowElementList;
struct FGeometry;
struct FSlateDebuggingElementTypeAddedEventArgs;

namespace OddAcre::NetWatchr
{
	/** Words a player can see on the screen now. */
	struct FSeen
	{
		FString Text;
		TWeakPtr<const SWidget> By;
		/** Their middle on the screen, in pixels from the top left, as the mouse is. */
		FVector2f Middle = FVector2f::ZeroVector;
		int32 Layer = 0;
		int32 Order = 0;
		/** Painted by a widget of the game's own, which may have many on it, and not by one that is only text. */
		bool bPainted = false;
	};

	/**
	 * What Slate really painted in the last frame, so that it makes no difference whether a game puts its words in text blocks or paints them itself.
	 * It looks on while the game paints, and changes nothing.
	 */
	class FScreenWords
	{
	public:
		FScreenWords();
		~FScreenWords();
		UE_NONCOPYABLE(FScreenWords);

		/** Everything on the screen that says exactly this, whatever its case and markup. */
		TArray<FSeen> Find(const FString& Words) const;

		/** Every word on the screen, and whether somebody is writing: what a player would see change. */
		FString All() const;

		/** Said of words the mouse goes straight through. */
		static const TCHAR* const TakesNoMouse;

		/** Why a click on the middle of these wouldn't work for a player, or empty when it would. */
		FString InTheWay(const FSeen& Words) const;

		/** Whether they belong to something that is surely a control, and not only to text or a box that may take a click. */
		bool IsControl(const FSeen& Words) const { return Control(Words).IsValid(); }

		/** Whether something that takes letters has the focus. */
		bool IsWriting() const;

	private:
		/** A plain color over a part of the screen. */
		struct FPlain
		{
			TWeakPtr<const SWidget> By;
			/** From this box, whose corners are at zero and Size, to its window. */
			FSlateRenderTransform ToWindow;
			FVector2f Size = FVector2f::ZeroVector;
			int32 Layer = 0;
			int32 Order = 0;
			TOptional<FSlateClippingState> Clip;
		};

		struct FAdded
		{
			const SWidget* By;
			int32 Index;
			uint8 Type;
		};

		struct FView
		{
			TWeakPtr<const SWindow> Window;
			TArray<FSeen> Words;
			TArray<FPlain> Plains;
		};

		void BeginWindow(const FSlateWindowElementList& List);
		void BeginWidget(const SWidget* Widget, const FPaintArgs& Args, const FGeometry& Geometry, const FSlateRect& Culling, const FSlateWindowElementList& List, int32 Layer);
		void EndWidget(const SWidget* Widget, const FSlateWindowElementList& List, int32 Layer);
		void Added(const FSlateDebuggingElementTypeAddedEventArgs& Args);
		void EndWindow(const FSlateWindowElementList& List);
		TSharedPtr<const SWidget> Control(const FSeen& Words) const;
		bool FillsTheScreen(const SWidget& Widget) const;

		const FSlateWindowElementList* Painting = nullptr;
		TArray<const SWidget*> Inside;
		TArray<FAdded> Gathered;
		TArray<FView> Views;
	};
}

#endif
