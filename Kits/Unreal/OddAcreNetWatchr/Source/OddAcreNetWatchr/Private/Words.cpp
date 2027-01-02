#include "Words.h"

#if !UE_SERVER

#include "Debugging/SlateDebugging.h"
#include "Fonts/FontMeasure.h"
#include "Framework/Application/SlateApplication.h"
#include "Rendering/DrawElements.h"
#include "Styling/CoreStyle.h"
#include "Widgets/Input/SEditableText.h"
#include "Widgets/SWindow.h"
#include "Widgets/Text/SMultiLineEditableText.h"
#include "Widgets/Text/SRichTextBlock.h"
#include "Widgets/Text/STextBlock.h"

namespace OddAcre::NetWatchr
{
	namespace
	{
		constexpr float Faintest = 0.05f;
		constexpr float Solid = 0.95f;

		const FName TextBlock(TEXT("STextBlock"));
		const FName RichTextBlock(TEXT("SRichTextBlock"));
		const FName EditableText(TEXT("SEditableText"));
		const FName MultiLineEditableText(TEXT("SMultiLineEditableText"));
		const FName Viewport(TEXT("SViewport"));

		/** Without markup, and with one space wherever there are several. */
		FString Plain(const FString& Text)
		{
			FString Out;
			for (int32 i = 0; i < Text.Len(); ++i)
			{
				if (Text[i] == TEXT('<'))
				{
					int32 End = i + 1;
					while (End < Text.Len() && Text[End] != TEXT('<') && Text[End] != TEXT('>'))
					{
						++End;
					}
					if (End < Text.Len() && Text[End] == TEXT('>') && End > i + 1)
					{
						i = End;
						continue;
					}
				}
				if (!FChar::IsWhitespace(Text[i]))
				{
					Out.AppendChar(Text[i]);
				}
				else if (!Out.IsEmpty() && !Out.EndsWith(TEXT(" ")))
				{
					Out.AppendChar(TEXT(' '));
				}
			}
			return Out.TrimEnd().ToUpper();
		}

		/** What a widget that is only text says; false for any other. A password says nothing. */
		bool SaysItself(const SWidget& Widget, FString& OutText)
		{
			const FName Type = Widget.GetType();
			if (Type == TextBlock)
			{
				OutText = static_cast<const STextBlock&>(Widget).GetText().ToString();
			}
			else if (Type == RichTextBlock)
			{
				OutText = static_cast<const SRichTextBlock&>(Widget).GetText().ToString();
			}
			else if (Type == EditableText)
			{
				const SEditableText& Field = static_cast<const SEditableText&>(Widget);
				const FText Text = Field.GetText();
				OutText = Field.IsTextPassword() ? FString() : (Text.IsEmpty() ? Field.GetHintText() : Text).ToString();
			}
			else if (Type == MultiLineEditableText)
			{
				const SMultiLineEditableText& Field = static_cast<const SMultiLineEditableText&>(Widget);
				const FText Text = Field.GetText();
				OutText = (Text.IsEmpty() ? Field.GetHintText() : Text).ToString();
			}
			else
			{
				return false;
			}
			return true;
		}

		/** Whether a box is filled with its color alone. A picture may be clear anywhere, so it never counts. */
		bool IsPlain(const FSlateBoxElement& Box)
		{
			const FSlateShaderResourceProxy* Picture = Box.GetResourceProxy();
			return Box.GetTint().A >= Solid
				&& (!Picture || !Picture->Resource || Picture == FCoreStyle::Get().GetBrush("GenericWhiteBox")->GetRenderingResource().GetResourceProxy());
		}

		FString NameOf(const TSharedPtr<const SWidget>& Widget)
		{
			return !Widget ? TEXT("something without a name") : !Widget->GetTag().IsNone() ? TEXT("\"") + Widget->GetTag().ToString() + TEXT("\"") : TEXT("a ") + Widget->GetType().ToString();
		}

		/** What only puts others in their places, or only shows something. */
		bool IsIdle(const SWidget& Widget)
		{
			static const TSet<FName> Idle = {
				TextBlock, RichTextBlock, TEXT("SBox"), TEXT("SCanvas"), TEXT("SConstraintCanvas"), TEXT("SDPIScaler"), TEXT("SFxWidget"), TEXT("SGridPanel"), TEXT("SHorizontalBox"),
				TEXT("SImage"), TEXT("SInvalidationPanel"), TEXT("SObjectWidget"), TEXT("SOverlay"), TEXT("SSafeZone"), TEXT("SScaleBox"), TEXT("SScrollBox"), TEXT("SSpacer"),
				TEXT("SUniformGridPanel"), TEXT("SVerticalBox"), TEXT("SWidgetSwitcher"), TEXT("SWrapBox"),
			};
			return Idle.Contains(Widget.GetType());
		}
	}

	const TCHAR* const FScreenWords::TakesNoMouse = TEXT("it takes no mouse at all");

	FScreenWords::FScreenWords()
	{
		FSlateDebugging::BeginWindow.AddRaw(this, &FScreenWords::BeginWindow);
		FSlateDebugging::EndWindow.AddRaw(this, &FScreenWords::EndWindow);
		FSlateDebugging::ElementTypeAdded.AddRaw(this, &FScreenWords::Added);
		FSlateDebugging::BeginWidgetPaint.AddRaw(this, &FScreenWords::BeginWidget);
		FSlateDebugging::EndWidgetPaint.AddRaw(this, &FScreenWords::EndWidget);
	}

	FScreenWords::~FScreenWords()
	{
		FSlateDebugging::BeginWindow.RemoveAll(this);
		FSlateDebugging::EndWindow.RemoveAll(this);
		FSlateDebugging::ElementTypeAdded.RemoveAll(this);
		FSlateDebugging::BeginWidgetPaint.RemoveAll(this);
		FSlateDebugging::EndWidgetPaint.RemoveAll(this);
	}

	// Looking on while the game paints

	void FScreenWords::BeginWindow(const FSlateWindowElementList& List)
	{
		Painting = &List;
		Inside.Reset();
		Gathered.Reset();
	}

	void FScreenWords::BeginWidget(const SWidget* Widget, const FPaintArgs&, const FGeometry&, const FSlateRect&, const FSlateWindowElementList& List, int32)
	{
		if (&List == Painting)
		{
			Inside.Push(Widget);
		}
	}

	void FScreenWords::EndWidget(const SWidget*, const FSlateWindowElementList& List, int32)
	{
		if (&List == Painting && !Inside.IsEmpty())
		{
			Inside.Pop(EAllowShrinking::No);
		}
	}

	void FScreenWords::Added(const FSlateDebuggingElementTypeAddedEventArgs& Args)
	{
		// What it is made of is only known once the widget has filled it in.
		if (&Args.ElementList == Painting && !Inside.IsEmpty())
		{
			Gathered.Add({Inside.Last(), Args.ElementIndex, static_cast<uint8>(Args.ElementType)});
		}
	}

	void FScreenWords::EndWindow(const FSlateWindowElementList& List)
	{
		if (&List != Painting)
		{
			return;
		}
		const TSharedRef<const SWindow> Window = StaticCastSharedRef<const SWindow>(List.GetPaintWindow()->AsShared());
		const FVector2f Corner(Window->GetPositionInScreen());
		const FVector2f Size(Window->GetSizeInScreen());
		const TArray<FSlateClippingState>& Clips = List.GetClippingManager().GetClippingStates();
		const TSharedRef<FSlateFontMeasure> Ruler = FSlateApplication::Get().GetRenderer()->GetFontMeasureService();
		FView View;
		View.Window = Window;
		TMap<const SWidget*, FBox2f> Written;
		TMap<const SWidget*, int32> Known;

		const auto Shows = [&](const FSlateDrawElement& Element, const FVector2f& At) {
			const int32 Clip = Element.GetPrecachedClippingIndex();
			return At.X >= 0.0f && At.Y >= 0.0f && At.X < Size.X && At.Y < Size.Y && (!Clips.IsValidIndex(Clip) || Clips[Clip].IsPointInside(At));
		};
		const auto Text = [&](const FAdded& Each, int32 Order, const FSlateDrawElement& Element, float Alpha, const FVector2f& Long, const FString& Said) {
			if (Alpha < Faintest)
			{
				return;
			}
			const FVector2f Start(TransformPoint(Element.GetRenderTransform(), FVector2f::ZeroVector));
			const FVector2f End(TransformPoint(Element.GetRenderTransform(), Long));
			FString Own;
			if (SaysItself(*Each.By, Own))
			{
				// Lines, runs and a shadow: one text.
				FBox2f& Around = Written.FindOrAdd(Each.By, FBox2f(ForceInit));
				Around += Start;
				Around += End;
				const FVector2f Middle = Around.GetCenter();
				if (const int32* Before = Known.Find(Each.By))
				{
					FSeen& Words = View.Words[*Before];
					Words.Middle = Corner + Middle;
					Words.Layer = Element.GetLayer();
					Words.Order = Order;
				}
				else if (!Own.IsEmpty() && Shows(Element, Middle))
				{
					Known.Add(Each.By, View.Words.Add({Own, Each.By->AsWeak(), Corner + Middle, Element.GetLayer(), Order, false}));
				}
				return;
			}
			const FVector2f Middle = (Start + End) / 2.0f;
			if (Said.IsEmpty() || !Shows(Element, Middle))
			{
				return;
			}
			// A shadow is the same words again, a little beside them.
			constexpr float Beside = 6.0f;
			FSeen* Shadow = View.Words.FindByPredicate([&](const FSeen& Other) {
				return Other.By.HasSameObject(Each.By) && Other.Text == Said && FVector2f::Distance(Other.Middle, Corner + Middle) < Beside;
			});
			(Shadow ? *Shadow : View.Words.AddDefaulted_GetRef()) = {Said, Each.By->AsWeak(), Corner + Middle, Element.GetLayer(), Order, true};
		};
		const auto Box = [&](const FAdded& Each, int32 Order, const FSlateBoxElement& Element) {
			if (IsPlain(Element))
			{
				const int32 Clip = Element.GetPrecachedClippingIndex();
				View.Plains.Add({Each.By->AsWeak(), Element.GetRenderTransform(), FVector2f(Element.GetLocalSize()), Element.GetLayer(), Order,
					Clips.IsValidIndex(Clip) ? TOptional<FSlateClippingState>(Clips[Clip]) : TOptional<FSlateClippingState>()});
			}
		};

		const FSlateDrawElementMap& Elements = List.GetUncachedDrawElements();
		for (int32 Order = 0; Order < Gathered.Num(); ++Order)
		{
			const FAdded& Each = Gathered[Order];
			switch (static_cast<EElementType>(Each.Type))
			{
				case EElementType::ET_Text:
				{
					const FSlateTextElement& Element = Elements.Get<static_cast<uint8>(EElementType::ET_Text)>()[Each.Index];
					const float Scale = FMath::Max(Element.GetScale(), UE_KINDA_SMALL_NUMBER);
					Text(Each, Order, Element, Element.GetTint().A, FVector2f(Ruler->Measure(Element.ImmutableText, Element.GetFontInfo(), Scale)) / Scale, Element.ImmutableText);
					break;
				}
				case EElementType::ET_ShapedText:
				{
					const FSlateShapedTextElement& Element = Elements.Get<static_cast<uint8>(EElementType::ET_ShapedText)>()[Each.Index];
					Text(Each, Order, Element, Element.GetTint().A, FVector2f(Element.GetLocalSize()), FString());
					break;
				}
				case EElementType::ET_Box:
					Box(Each, Order, Elements.Get<static_cast<uint8>(EElementType::ET_Box)>()[Each.Index]);
					break;
				case EElementType::ET_RoundedBox:
					Box(Each, Order, Elements.Get<static_cast<uint8>(EElementType::ET_RoundedBox)>()[Each.Index]);
					break;
				default:
					break;
			}
		}
		Views.RemoveAll([&](const FView& Old) { return !Old.Window.IsValid() || Old.Window == Window; });
		Views.Add(MoveTemp(View));
		Painting = nullptr;
	}

	// What a player sees, and what the mouse would reach

	TArray<FSeen> FScreenWords::Find(const FString& Words) const
	{
		const FString Wanted = Plain(Words);
		TArray<FSeen> Found;
		for (const FView& View : Views)
		{
			Found.Append(View.Words.FilterByPredicate([&](const FSeen& Each) { return Each.By.IsValid() && Plain(Each.Text) == Wanted; }));
		}
		return Found;
	}

	FString FScreenWords::All() const
	{
		TArray<FString> Said;
		for (const FView& View : Views)
		{
			for (const FSeen& Each : View.Words)
			{
				Said.Add(Each.Text);
			}
		}
		Said.Sort();
		return FString::Join(Said, TEXT("\n")) + (IsWriting() ? TEXT("\n1") : TEXT("\n0"));
	}

	bool FScreenWords::IsWriting() const
	{
		const TSharedPtr<SWidget> Focused = FSlateApplication::Get().GetKeyboardFocusedWidget();
		if (!Focused)
		{
			return false;
		}
		// Nobody but the game knows whether a widget that paints its own words takes letters now.
		return Focused->GetType() == EditableText || Focused->GetType() == MultiLineEditableText || Views.ContainsByPredicate([&](const FView& View) {
			return View.Words.ContainsByPredicate([&](const FSeen& Each) { return Each.bPainted && Each.By.HasSameObject(Focused.Get()); });
		});
	}

	bool FScreenWords::FillsTheScreen(const SWidget& Widget) const
	{
		const FSlateRect Its = Widget.GetPaintSpaceGeometry().GetRenderBoundingRect();
		const TSharedPtr<SWindow> Window = FSlateApplication::Get().FindWidgetWindow(ConstCastSharedRef<SWidget>(Widget.AsShared()));
		const FVector2f Size = Window ? FVector2f(Window->GetSizeInScreen()) : FVector2f::ZeroVector;
		return Its.Left <= 1.0f && Its.Top <= 1.0f && Its.Right >= Size.X - 1.0f && Its.Bottom >= Size.Y - 1.0f;
	}

	TSharedPtr<const SWidget> FScreenWords::Control(const FSeen& Words) const
	{
		const TSharedPtr<const SWidget> By = Words.By.Pin();
		if (Words.bPainted)
		{
			return By;
		}
		for (TSharedPtr<const SWidget> At = By; At && At->GetType() != Viewport && !At->Advanced_IsWindow(); At = At->GetParentWidget())
		{
			if (At->SupportsKeyboardFocus() && !FillsTheScreen(*At))
			{
				return At;
			}
		}
		return nullptr;
	}

	FString FScreenWords::InTheWay(const FSeen& Words) const
	{
		const TSharedPtr<const SWidget> By = Words.By.Pin();
		if (!By)
		{
			return TEXT("it has just gone");
		}
		for (TSharedPtr<const SWidget> At = By; At; At = At->GetParentWidget())
		{
			if (!At->IsEnabled())
			{
				return TEXT("it is disabled");
			}
		}
		FSlateApplication& Slate = FSlateApplication::Get();
		if (const TSharedPtr<const FSlateUser> User = Slate.GetCursorUser(); User && User->HasCursorCapture())
		{
			return TEXT("the game keeps the mouse for itself, so no button hears it");
		}
		// Disabled widgets too: one on top takes the mouse away from what is under it.
		const FWidgetPath Path = Slate.LocateWindowUnderMouse(Words.Middle, Slate.GetInteractiveTopLevelWindows(), true);
		if (!Path.IsValid())
		{
			return TakesNoMouse;
		}
		const auto IsOnPath = [&Path](const TSharedPtr<const SWidget>& Widget) {
			for (int32 i = 0; i < Path.Widgets.Num(); ++i)
			{
				if (Path.Widgets[i].Widget == Widget)
				{
					return true;
				}
			}
			return false;
		};
		const TSharedRef<const SWidget> First = Path.GetLastWidget();
		const TSharedPtr<const SWidget> On = Control(Words);
		if (On ? !IsOnPath(On) : First != By && !IsOnPath(By->GetParentWidget()))
		{
			for (TSharedPtr<const SWidget> At = On ? On : By; At; At = At->GetParentWidget())
			{
				if (At == First)
				{
					return TakesNoMouse;
				}
			}
			return TEXT("it is covered by ") + NameOf(First);
		}
		if (!On)
		{
			// Slate doesn't say whether a box of the game's own answers to a click, so one that could is allowed.
			bool bMay = false;
			for (TSharedPtr<const SWidget> At = First; At && At->GetType() != Viewport && !At->Advanced_IsWindow() && !bMay; At = At->GetParentWidget())
			{
				bMay = !IsIdle(*At) && At->GetVisibility().IsHitTestVisible() && !FillsTheScreen(*At);
			}
			if (!bMay)
			{
				return TEXT("nothing there takes a click");
			}
		}
		for (const FView& View : Views)
		{
			const TSharedPtr<const SWindow> Window = View.Window.Pin();
			if (!Window || Window != Path.GetWindow())
			{
				continue;
			}
			const FVector2f At = Words.Middle - FVector2f(Window->GetPositionInScreen());
			for (const FPlain& Above : View.Plains)
			{
				const FVector2f In(TransformPoint(Inverse(Above.ToWindow), At));
				if ((Above.Layer > Words.Layer || (Above.Layer == Words.Layer && Above.Order > Words.Order)) && In.X >= 0.0f && In.Y >= 0.0f && In.X <= Above.Size.X && In.Y <= Above.Size.Y
					&& (!Above.Clip || Above.Clip->IsPointInside(At)))
				{
					return TEXT("it is hidden behind ") + NameOf(Above.By.Pin());
				}
			}
		}
		return FString();
	}
}

#endif
