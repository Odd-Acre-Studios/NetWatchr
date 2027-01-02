using NUnit.Framework;
using OddAcre.KitGame.Contracts;

namespace OddAcre.KitGame.EditTests
{
    public sealed class GreetingTests
    {
        [Test]
        public void APlayerIsGreetedByName() => Assert.That(Greeting.To("Ann"), Is.EqualTo("Hello Ann"));

        /// <summary>To see that <c>netwatchr-cli test</c> notices: it runs only when a filter names it.</summary>
        [Test]
        [Explicit]
        public void ThisOneFails() => Assert.That(Greeting.To("Ann"), Is.EqualTo("Goodbye"));
    }
}
