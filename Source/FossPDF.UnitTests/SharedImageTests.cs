using System;
using FluentAssertions;
using NUnit.Framework;

namespace FossPDF.UnitTests
{
    [TestFixture]
    public class SharedImageTests
    {
        [Test]
        public void InvalidImageDataThrowsClearError()
        {
            Action action = () => Infrastructure.Image.FromBinaryData(new byte[] { 1, 2, 3 });

            action.Should().Throw<ArgumentException>().WithMessage("Cannot decode the provided image*");
        }
    }
}
