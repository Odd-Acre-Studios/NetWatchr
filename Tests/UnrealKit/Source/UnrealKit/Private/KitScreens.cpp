#include "KitScreens.h"

#include "Brushes/SlateColorBrush.h"
#include "Framework/Application/SlateApplication.h"
#include "Rendering/DrawElements.h"
#include "Styling/CoreStyle.h"
#include "Widgets/Input/SButton.h"
#include "Widgets/Input/SEditableTextBox.h"
#include "Widgets/Layout/SBorder.h"
#include "Widgets/Layout/SConstraintCanvas.h"
#include "Widgets/SLeafWidget.h"
#include "Widgets/Text/SRichTextBlock.h"
#include "Widgets/Text/STextBlock.h"

namespace
{
	FSlateFontInfo Font() { return FCoreStyle::GetDefaultFontStyle("Regular", 20); }

	const FSlateBrush* Flat()
	{
		static const FSlateColorBrush Brush(FLinearColor::White);
		return &Brush;
	}

	/** Two words on one widget that paints them itself and finds out which was clicked, as a game does that draws its whole interface. */
	class SPaintedSign final : public SLeafWidget
	{
	public:
		SLATE_BEGIN_ARGS(SPaintedSign) : _Shy(false) {}
			/** Takes the mouse only while it is over the words, so that a click elsewhere reaches the world behind. */
			SLATE_ARGUMENT(bool, Shy)
			SLATE_ARGUMENT(FString, First)
			SLATE_ARGUMENT(FString, Second)
			SLATE_EVENT(FKitSaid, OnChosen)
		SLATE_END_ARGS()

		void Construct(const FArguments& Args)
		{
			OnChosen = Args._OnChosen;
			Names[0] = Args._First;
			Names[1] = Args._Second;
			if (Args._Shy)
			{
				SetVisibility(EVisibility::HitTestInvisible);
				SetCanTick(true);
			}
			bShy = Args._Shy;
		}

		virtual void Tick(const FGeometry& Geometry, const double, const float) override
		{
			if (bShy)
			{
				SetVisibility(Geometry.IsUnderLocation(FSlateApplication::Get().GetCursorPos()) ? EVisibility::Visible : EVisibility::HitTestInvisible);
			}
		}

		virtual FVector2D ComputeDesiredSize(float) const override { return FVector2D(300.0, 100.0); }
		virtual bool SupportsKeyboardFocus() const override { return true; }

		virtual int32 OnPaint(const FPaintArgs&, const FGeometry& Geometry, const FSlateRect&, FSlateWindowElementList& Out, int32 Layer, const FWidgetStyle&, bool) const override
		{
			for (int32 i = 0; i < 2; ++i)
			{
				const FPaintGeometry Half = Geometry.ToPaintGeometry(FVector2f(300.0f, 46.0f), FSlateLayoutTransform(FVector2f(0.0f, i * 50.0f)));
				FSlateDrawElement::MakeBox(Out, Layer, Half, Flat(), ESlateDrawEffect::None, FLinearColor(0.1f, 0.05f, 0.2f));
				const FSlateLayoutTransform Inset(FVector2f(20.0f, i * 50.0f + 8.0f));
				FSlateDrawElement::MakeText(Out, Layer + 1, Geometry.ToPaintGeometry(FVector2f(280.0f, 30.0f), Inset), Names[i], Font(), ESlateDrawEffect::None, FLinearColor::White);
			}
			return Layer + 1;
		}

		virtual FReply OnMouseButtonDown(const FGeometry& Geometry, const FPointerEvent& Event) override
		{
			OnChosen.ExecuteIfBound(Names[Geometry.AbsoluteToLocal(Event.GetScreenSpacePosition()).Y < 50.0f ? 0 : 1]);
			return FReply::Handled();
		}

	private:
		FString Names[2];
		bool bShy = false;
		FKitSaid OnChosen;
	};
}

void SKitScreens::Construct(const FArguments& Args)
{
	OnChosen = Args._OnChosen;
	OnNamed = Args._OnNamed;
	SetVisibility(EVisibility::SelfHitTestInvisible);
	ChildSlot[SAssignNew(Canvas, SConstraintCanvas)];
}

void SKitScreens::Title(const FString& Save)
{
	Clear(TEXT("Unreal Kit Game"));
	const FVector2D Size(300.0, 50.0);
	Put(Say(Save), {0.0, -250.0}, {900.0, 50.0});
	Put(Button(TEXT("New game")), {0.0, -150.0}, Size);
	Put(Button(TEXT("<NormalText>Options</>")), {0.0, -90.0}, Size);
	Put(Button(TEXT("Credits"), false), {0.0, -30.0}, Size);
	Put(Button(TEXT("Covered")), {0.0, 30.0}, Size);
	Put(SNew(SBorder).BorderImage(Flat()).BorderBackgroundColor(FLinearColor(0.0f, 0.0f, 0.0f, 0.2f)).Tag(TEXT("Fog")), {0.0, 30.0}, Size, 1.0f);
	Put(Button(TEXT("Twice")), {0.0, 90.0}, Size);
	Put(Button(TEXT("Twice")), {0.0, 150.0}, Size);
	Put(Button(TEXT("Nothing")), {350.0, -30.0}, Size);
	Put(Button(TEXT("Fade")), {350.0, 30.0}, Size);
	Put(SNew(SPaintedSign).First(TEXT("Painted map")).Second(TEXT("Painted bag")).OnChosen(OnChosen), {-350.0, 0.0}, {300.0, 100.0});
	Put(SNew(SPaintedSign).Shy(true).First(TEXT("Shy map")).Second(TEXT("Shy bag")).OnChosen(OnChosen), {-350.0, 150.0}, {300.0, 100.0});
	Put(Button(TEXT("Alone")), {-350.0, -150.0}, Size);
	Put(Button(TEXT("Quit")), {350.0, 150.0}, Size);
	// A heading that says what a button says, and a button that stands under a plain color that lets the mouse through.
	Put(Say(TEXT("Credits")), {350.0, -150.0}, Size);
	Put(Button(TEXT("Behind")), {350.0, 90.0}, Size);
	Put(SNew(SBorder).BorderImage(Flat()).BorderBackgroundColor(FLinearColor(0.02f, 0.0f, 0.0f)).Visibility(EVisibility::HitTestInvisible).Tag(TEXT("Curtain")), {350.0, 90.0}, Size, 1.0f);
}

void SKitScreens::AskName()
{
	Clear(TEXT("Who are you?"));
	Put(SAssignNew(Field, SEditableTextBox).Font(Font()).HintText(FText::FromString(TEXT("Your name"))), {0.0, -60.0}, {400.0, 50.0});
	const TWeakPtr<SEditableTextBox> Box = Field;
	Put(SNew(SButton).HAlign(HAlign_Center).VAlign(VAlign_Center)
		.IsEnabled_Lambda([Box] { return Box.IsValid() && !Box.Pin()->GetText().IsEmpty(); })
		.OnClicked_Lambda([this, Box] {
			OnNamed.ExecuteIfBound(Box.Pin()->GetText().ToString());
			return FReply::Handled();
		})[Say(TEXT("Start"))], {0.0, 30.0}, {300.0, 50.0});
}

void SKitScreens::World(const FString& Greeting) { Clear(Greeting); }

void SKitScreens::Note(const FString& Text) { Said->SetText(FText::FromString(Text)); }

void SKitScreens::Hear(const FString& Text) { Heard->SetText(FText::FromString(Text)); }

void SKitScreens::Fade(float Seconds)
{
	const TSharedRef<SWidget> Black = SNew(SBorder).BorderImage(Flat()).BorderBackgroundColor(FLinearColor::Black).Visibility(EVisibility::HitTestInvisible).Tag(TEXT("Fade"));
	Put(Black, FVector2D::ZeroVector, {8000.0, 8000.0}, 2.0f);
	RegisterActiveTimer(Seconds, FWidgetActiveTimerDelegate::CreateLambda([this, Weak = Black.ToWeakPtr()](double, float) {
		if (const TSharedPtr<SWidget> Still = Weak.Pin())
		{
			Canvas->RemoveSlot(Still.ToSharedRef());
		}
		return EActiveTimerReturnType::Stop;
	}));
}

void SKitScreens::Clear(const FString& Title)
{
	Canvas->ClearChildren();
	Field.Reset();
	Put(Say(Title), {0.0, -310.0}, {900.0, 50.0});
	Put(SAssignNew(Said, STextBlock).Font(Font()).Justification(ETextJustify::Center), {0.0, 300.0}, {900.0, 50.0});
	Put(SAssignNew(Heard, STextBlock).Font(Font()).Justification(ETextJustify::Center), {0.0, 240.0}, {900.0, 50.0});
}

void SKitScreens::Put(const TSharedRef<SWidget>& Widget, FVector2D At, FVector2D Size, float Order)
{
	Canvas->AddSlot().Anchors(FAnchors(0.5f)).Alignment(FVector2D(0.5)).Offset(FMargin(At.X, At.Y, Size.X, Size.Y)).ZOrder(Order)[Widget];
}

TSharedRef<SWidget> SKitScreens::Button(const FString& Words, TAttribute<bool> bEnabled)
{
	const bool bRich = Words.Contains(TEXT("<"));
	const FString Name = Words.Replace(TEXT("<NormalText>"), TEXT("")).Replace(TEXT("</>"), TEXT(""));
	static const FTextBlockStyle Style = FTextBlockStyle(FCoreStyle::Get().GetWidgetStyle<FTextBlockStyle>("NormalText")).SetFont(Font());
	const TSharedRef<SWidget> Text = bRich ? StaticCastSharedRef<SWidget>(SNew(SRichTextBlock).Text(FText::FromString(Words)).TextStyle(&Style).DecoratorStyleSet(&FCoreStyle::Get())) : StaticCastSharedRef<SWidget>(Say(Words));
	return SNew(SButton).HAlign(HAlign_Center).VAlign(VAlign_Center).IsEnabled(bEnabled).OnClicked_Lambda([this, Name] {
		OnChosen.ExecuteIfBound(Name);
		return FReply::Handled();
	})[Text];
}

TSharedRef<STextBlock> SKitScreens::Say(const FString& Words) const { return SNew(STextBlock).Text(FText::FromString(Words)).Font(Font()).Justification(ETextJustify::Center); }
