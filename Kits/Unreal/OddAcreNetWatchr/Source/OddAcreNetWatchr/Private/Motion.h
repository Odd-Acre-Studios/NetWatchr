#pragma once

#include "CoreMinimal.h"

#include <coroutine>

namespace OddAcre::NetWatchr
{
	/**
	 * Something that takes some frames, written as one function: co_await FNextFrame() waits for the next one, co_await another motion does
	 * all of it, and co_await FFail(why) ends everything, the motions that wait for this one too.
	 * What one is given is kept by value: whoever started it is gone by the next frame.
	 */
	class FMotion
	{
	public:
		struct promise_type;
		using FHandle = std::coroutine_handle<promise_type>;

		struct promise_type
		{
			/** The motion somebody continues. It alone uses Leaf, what is going on inside it now, and Problem. */
			promise_type* Root = this;
			FHandle Outer;
			FHandle Leaf;
			FString Problem;

			struct FEnd
			{
				bool await_ready() const noexcept { return false; }
				std::coroutine_handle<> await_suspend(FHandle Self) const noexcept
				{
					const FHandle Back = Self.promise().Outer;
					if (!Back)
					{
						return std::noop_coroutine();
					}
					Self.promise().Root->Leaf = Back;
					return Back;
				}
				void await_resume() const noexcept {}
			};

			FMotion get_return_object()
			{
				Leaf = FHandle::from_promise(*this);
				return FMotion(Leaf);
			}
			std::suspend_always initial_suspend() const noexcept { return {}; }
			FEnd final_suspend() const noexcept { return {}; }
			void return_void() const {}
			void unhandled_exception() const {}
		};

		FMotion(FMotion&& Other) : Handle(Other.Handle) { Other.Handle = nullptr; }
		FMotion& operator=(FMotion&& Other)
		{
			Swap(Handle, Other.Handle);
			return *this;
		}
		FMotion(const FMotion&) = delete;
		FMotion& operator=(const FMotion&) = delete;
		~FMotion()
		{
			if (Handle)
			{
				Handle.destroy();
			}
		}

		bool await_ready() const noexcept { return false; }
		FHandle await_suspend(FHandle Waiting) const noexcept
		{
			promise_type& Mine = Handle.promise();
			Mine.Outer = Waiting;
			Mine.Root = Waiting.promise().Root;
			Mine.Root->Leaf = Handle;
			return Handle;
		}
		void await_resume() const noexcept {}

		/** Goes on to where it next waits for a frame. False once it is over, done or failed. */
		bool Continue()
		{
			Handle.promise().Leaf.resume();
			return !Handle.done() && Handle.promise().Problem.IsEmpty();
		}

		/** Why it failed, or empty. */
		const FString& Problem() const { return Handle.promise().Problem; }

	private:
		explicit FMotion(FHandle InHandle) : Handle(InHandle) {}

		FHandle Handle;
	};

	using FNextFrame = std::suspend_always;

	struct FFail
	{
		FString Why;

		bool await_ready() const noexcept { return false; }
		void await_suspend(FMotion::FHandle Here) const { Here.promise().Root->Problem = Why; }
		void await_resume() const noexcept {}
	};
}
