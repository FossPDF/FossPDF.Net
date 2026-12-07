using System.Linq;
using FluentAssertions;
using FossPDF.Drawing;
using FossPDF.Elements;
using FossPDF.Elements.Table;
using FossPDF.Fluent;
using FossPDF.Helpers;
using FossPDF.Infrastructure;
using NUnit.Framework;

namespace FossPDF.UnitTests
{
    [TestFixture]
    public class TableColumnWidthTests
    {
        private static Container CreateTable(bool allowShrink, bool allowGrow)
        {
            var container = new Container();

            container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(100, allowShrink: allowShrink);
                    columns.RelativeColumn(allowGrow: allowGrow);
                });

                table.Cell().Width(40).Height(10);
                table.Cell().Width(60).Height(10);
            });

            return container;
        }

        private static Table GetContentTable(Container container)
        {
            Table? result = null;
            container.VisitChildren(x => result ??= x is Table { Cells.Count: > 0 } table ? table : null);
            return result!;
        }

        private static void Prepare(Container container)
        {
            var pageContext = new PageContext { FontManager = FontManager.MakeDocumentSpecific() };
            pageContext.SetPageNumber(1);
            container.InjectDependencies(pageContext, new FreeCanvas());
            container.VisitChildren(x => (x as IStateResettable)?.ResetState());
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void ColumnWidthsFollowTheAvailableWidth(bool allowShrink, bool allowGrow)
        {
            var container = CreateTable(allowShrink, allowGrow);
            Prepare(container);
            var table = GetContentTable(container);

            // first measured with unlimited space (as Row.AutoItem or ScaleToFit may do)...
            table.Measure(new Size(1000, 1000));

            // ...then with the real width: the table must still fit
            var measurement = table.Measure(new Size(300, 1000));

            measurement.Type.Should().Be(SpacePlanType.FullRender);
            measurement.Width.Should().BeApproximately(300, Size.Epsilon);
            table.Columns.Sum(x => x.Width).Should().BeApproximately(300, Size.Epsilon);
        }

        [Test]
        public void ShrinkColumnUsesWidestCell()
        {
            var container = CreateTable(allowShrink: true, allowGrow: false);
            Prepare(container);
            var table = GetContentTable(container);

            table.Measure(new Size(300, 1000));

            table.Columns[0].Width.Should().BeApproximately(40, Size.Epsilon);
            table.Columns[1].Width.Should().BeApproximately(260, Size.Epsilon);
        }

        [Test]
        public void GrowingColumnWithOnlySpanningCellsDoesNotThrow()
        {
            var document = Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A5);
                page.Content().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(50, allowShrink: true);
                        columns.ConstantColumn(50, allowGrow: true);
                    });

                    // the second column has no single-column cell
                    table.Cell().ColumnSpan(2).Height(10);
                    table.Cell().Width(20).Height(10);
                });
            }));

            document.Invoking(x => x.GeneratePdf()).Should().NotThrow();
        }
    }
}
