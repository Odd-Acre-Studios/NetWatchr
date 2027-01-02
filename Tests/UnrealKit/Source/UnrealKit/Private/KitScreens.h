#pragma once

#include "Widgets/SCompoundWidget.h"

class SConstraintCanvas;
class SEditableTextBox;
class STextBlock;

DECLARE_DELEGATE_OneParam(FKitSaid, const FString&);

/** What the small game shows. It says on the screen what reached it, so a picture or a step can tell. */
class SKitScreens final : public SCompoundWidget
{
public:
	SLATE_BEGIN_ARGS(SKitScreens) {}
		SLATE_EVENT(FKitSaid, OnChosen)
		SLATE_EVENT(FKitSaid, OnNamed)
	SLATE_END_ARGS()

	void Construct(const FArguments& Args);

	void Title(const FString& Save);
	void AskName();
	void World(const FString& Greeting);
	void Note(const FString& Text);
	void Hear(const FString& Text);

	/** Covers everything in black that lets the mouse through, for so long. */
	void Fade(float Seconds);

private:
	void Clear(const FString& Title);
	void Put(const TSharedRef<SWidget>& Widget, FVector2D At, FVector2D Size, float Order = 0.0f);
	TSharedRef<SWidget> Button(const FString& Words, TAttribute<bool> bEnabled = true);
	TSharedRef<STextBlock> Say(const FString& Words) const;

	TSharedPtr<SConstraintCanvas> Canvas;
	TSharedPtr<STextBlock> Said;
	TSharedPtr<STextBlock> Heard;
	TSharedPtr<SEditableTextBox> Field;
	FKitSaid OnChosen;
	FKitSaid OnNamed;
};
