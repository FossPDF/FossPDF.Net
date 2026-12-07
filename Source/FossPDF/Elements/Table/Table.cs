using System;
using System.Collections.Generic;
using System.Linq;
using FossPDF.Drawing;
using FossPDF.Infrastructure;

namespace FossPDF.Elements.Table
{
    internal class Table : Element, IStateResettable, IContentDirectionAware
    {
        public ContentDirection ContentDirection { get; set; }
        
        public List<TableColumnDefinition> Columns { get; set; } = new();
        public List<TableCell> Cells { get; set; } = new();
        public List<TableCell> AllCells { get; set; } = new();

        // shared by the header, content and footer tables, so all three use the same column widths
        public TableColumnWidthCache ColumnWidthCache { get; set; } = new();

        public bool ExtendLastCellsToTableBottom { get; set; }
        
        private bool CacheInitialized { get; set; }
        private int StartingRowsCount { get; set; }
        private int RowsCount { get; set; }
        private int CurrentRow { get; set; }
        
        // cache that stores all cells
        // first index: row number
        // inner table: list of all cells that ends at the corresponding row
        private TableCell[][] CellsCache { get; set; }
        private int MaxRow { get; set; }
        private int MaxRowSpan { get; set; }
        
        internal override IEnumerable<Element?> GetChildren()
        {
            return Cells;
        }

        public void ResetState()
        {
            Initialize();
            
            foreach (var x in Cells)
                x.IsRendered = false;
            
            CurrentRow = 1;
        }
        
        private void Initialize()
        {
            if (CacheInitialized)
                return;

            StartingRowsCount = Cells.Select(x => x.Row).DefaultIfEmpty(0).Max();
            RowsCount = Cells.Select(x => x.Row + x.RowSpan - 1).DefaultIfEmpty(0).Max();
            Cells = Cells.OrderBy(x => x.Row).ThenBy(x => x.Column).ToList();
            BuildCache();

            CacheInitialized = true;
        }

        private void BuildCache()
        {
            if (CellsCache != null)
                return;

            if (Cells.Count == 0)
            {
                MaxRow = 0;
                MaxRowSpan = 1;
                CellsCache = Array.Empty<TableCell[]>();
                
                return;
            }
            
            var groups = Cells
                .GroupBy(x => x.Row + x.RowSpan - 1)
                .ToDictionary(x => x.Key, x => x.OrderBy(x => x.Column).ToArray());

            MaxRow = groups.Max(x => x.Key);
            MaxRowSpan = Cells.Max(x => x.RowSpan);

            CellsCache = Enumerable
                .Range(0, MaxRow + 1)
                .Select(x => groups.TryGetValue(x, out var value) ? value : Array.Empty<TableCell>())
                .ToArray();
        }
        
        internal override SpacePlan Measure(Size availableSpace)
        {
            if (!Cells.Any())
                return SpacePlan.FullRender(Size.Zero);
            
            UpdateColumnsWidth(availableSpace.Width);
            var renderingCommands = PlanLayout(availableSpace);

            if (!renderingCommands.Any())
                return SpacePlan.Wrap();
            
            var width = Columns.Sum(x => x.Width);
            var height = renderingCommands.Max(x => x.Offset.Y + x.Size.Height);
            var tableSize = new Size(width, height);

            if (tableSize.Width > availableSpace.Width + Size.Epsilon)
                return SpacePlan.Wrap();

            return FindLastRenderedRow(renderingCommands) == StartingRowsCount 
                ? SpacePlan.FullRender(tableSize) 
                : SpacePlan.PartialRender(tableSize);
        }

        internal override void Draw(Size availableSpace)
        {
            UpdateColumnsWidth(availableSpace.Width);
            var renderingCommands = PlanLayout(availableSpace);

            foreach (var command in renderingCommands.OrderBy(x => x.Cell.ZIndex))
            {
                if (command.Measurement.Type == SpacePlanType.FullRender)
                    command.Cell.IsRendered = true;

                if (command.Measurement.Type == SpacePlanType.Wrap)
                    continue;
                
                var offset = ContentDirection == ContentDirection.LeftToRight
                    ? command.Offset
                    : new Position(availableSpace.Width - command.Offset.X - command.Size.Width, command.Offset.Y);
                
                Canvas.Translate(offset);
                command.Cell.Draw(command.Size);
                Canvas.Translate(offset.Reverse());
            }

            CurrentRow = FindLastRenderedRow(renderingCommands) + 1;
            
            var isFullRender = FindLastRenderedRow(renderingCommands) == StartingRowsCount;
            
            if (isFullRender)
                ResetState();
        }

        private int FindLastRenderedRow(ICollection<TableCellRenderingCommand> commands)
        {
            return commands
                .GroupBy(x => x.Cell.Row)
                .Where(x => x.All(y => y.Cell.IsRendered || y.Measurement.Type == SpacePlanType.FullRender))
                .Select(x => x.Key)
                .DefaultIfEmpty(0)
                .Max();
        }
        
        private void UpdateColumnsWidth(float availableWidth)
        {
            // fixed columns are cheap to compute and depend only on the available width
            if (!Columns.Any(x => x.AllowShrink || x.AllowGrow))
            {
                SetRelativeAndConstantWidths(availableWidth);
                return;
            }

            // auto-sized columns measure every cell, so cache the result per available width;
            // the table may be measured at several widths (e.g. inside ScaleToFit or Row.AutoItem)
            if (!ColumnWidthCache.TryGetValue(availableWidth, out var widths))
            {
                widths = CalculateAutoSizedWidths(availableWidth);
                ColumnWidthCache[availableWidth] = widths;
            }

            for (var i = 0; i < Columns.Count; i++)
                Columns[i].Width = widths[i];
        }

        private void SetRelativeAndConstantWidths(float availableWidth)
        {
            var constantWidth = Columns.Sum(x => x.ConstantSize);
            var relativeWidth = Columns.Sum(x => x.RelativeSize);

            var widthPerRelativeUnit = (relativeWidth > 0) ? (availableWidth - constantWidth) / relativeWidth : 0;

            foreach (var column in Columns)
                column.Width = column.ConstantSize + column.RelativeSize * widthPerRelativeUnit;
        }

        private float[] CalculateAutoSizedWidths(float availableWidth)
        {
            SetRelativeAndConstantWidths(availableWidth);

            var singleCells = AllCells.Where(c => c is { ColumnSpan: 1, RowSpan: 1 }).ToList();
            var naturalWidths = new Dictionary<int, float>();

            // the widest single-column cell in the column; a column with no such cells keeps its width
            float GetNaturalWidth(int index)
            {
                if (naturalWidths.TryGetValue(index, out var cached))
                    return cached;

                var cellsInColumn = singleCells.Where(c => c.Column == index + 1).ToList();

                var width = cellsInColumn.Any()
                    ? cellsInColumn.Max(c => c.Measure(Size.Max).Width)
                    : Columns[index].Width;

                naturalWidths[index] = width;
                return width;
            }

            for (var index = 0; index < Columns.Count; index++)
            {
                var column = Columns[index];

                if (column.AllowShrink)
                    column.Width = Math.Min(column.Width, GetNaturalWidth(index));
            }

            var growingColumns = Enumerable
                .Range(0, Columns.Count)
                .Where(index => Columns[index].AllowGrow)
                .ToList();

            var remainingWidth = availableWidth - Columns.Sum(c => c.Width);

            while (remainingWidth > Size.Epsilon && growingColumns.Any())
            {
                var growStep = remainingWidth / growingColumns.Count;
                var anyColumnHasGrown = false;

                foreach (var index in growingColumns)
                {
                    var column = Columns[index];
                    var newWidth = Math.Min(column.Width + growStep, Math.Max(column.Width, GetNaturalWidth(index)));

                    if (newWidth > column.Width + Size.Epsilon)
                        anyColumnHasGrown = true;

                    column.Width = newWidth;
                    remainingWidth = availableWidth - Columns.Sum(c => c.Width);

                    if (remainingWidth <= Size.Epsilon)
                        break;
                }

                if (!anyColumnHasGrown)
                    break;
            }

            if (remainingWidth > 0)
                Columns.Last().Width += remainingWidth;

            return Columns.Select(x => x.Width).ToArray();
        }

        private ICollection<TableCellRenderingCommand> PlanLayout(Size availableSpace)
        {
            var columnOffsets = GetColumnLeftOffsets(Columns);
            
            var commands = GetRenderingCommands();

            if (!commands.Any())
                return commands;

            if (ExtendLastCellsToTableBottom)
            {
                var tableHeight = commands.Max(cell => cell.Offset.Y + cell.Size.Height);
                AdjustLastCellSizes(tableHeight, commands);
            }

            return commands;

            static float[] GetColumnLeftOffsets(IList<TableColumnDefinition> columns)
            {
                var cellOffsets = new float[columns.Count + 1];
                cellOffsets[0] = 0;

                foreach (var column in Enumerable.Range(1, cellOffsets.Length - 1))
                    cellOffsets[column] = columns[column - 1].Width + cellOffsets[column - 1];

                return cellOffsets;
            }
            
            ICollection<TableCellRenderingCommand> GetRenderingCommands()
            {
                var rowBottomOffsets = new DynamicDictionary<int, float>();
                var commands = new List<TableCellRenderingCommand>();
                
                var cellsToTry = Enumerable
                    .Range(CurrentRow, MaxRow - CurrentRow + 1)
                    .SelectMany(x => CellsCache[x]);
                
                var currentRow = CurrentRow;
                var maxRenderingRow = RowsCount;
                
                foreach (var cell in cellsToTry)
                {
                    // update position of previous row
                    if (cell.Row > currentRow)
                    {
                        rowBottomOffsets[currentRow] = Math.Max(rowBottomOffsets[currentRow], rowBottomOffsets[currentRow - 1]);
                            
                        if (rowBottomOffsets[currentRow - 1] > availableSpace.Height + Size.Epsilon)
                            break;

                        foreach (var row in Enumerable.Range(cell.Row, cell.Row - currentRow))
                            rowBottomOffsets[row] = Math.Max(rowBottomOffsets[row - 1], rowBottomOffsets[row]);
                        
                        currentRow = cell.Row;
                    }
                    
                    // cell visibility optimizations
                    if (cell.Row > maxRenderingRow + MaxRowSpan)
                        break;

                    // calculate cell position / size
                    var topOffset = rowBottomOffsets[cell.Row - 1];
                    
                    var availableWidth = GetCellWidth(cell);
                    var availableHeight = availableSpace.Height - topOffset;
                    var availableCellSize = new Size(availableWidth, availableHeight);

                    var cellSize = cell.Measure(availableCellSize);

                    // corner case: if cell within the row is not fully rendered, do not attempt to render next row
                    if (cellSize.Type == SpacePlanType.PartialRender)
                    {
                        maxRenderingRow = Math.Min(maxRenderingRow, cell.Row + cell.RowSpan - 1);
                    }

                    // corner case: if cell within the row want to wrap to the next page, do not attempt to render this row
                    if (cellSize.Type == SpacePlanType.Wrap)
                    {
                        maxRenderingRow = Math.Min(maxRenderingRow, cell.Row - 1);
                        continue;
                    }

                    // update position of the last row that cell occupies
                    var bottomRow = cell.Row + cell.RowSpan - 1;
                    rowBottomOffsets[bottomRow] = Math.Max(rowBottomOffsets[bottomRow], topOffset + cellSize.Height);

                    // accept cell to be rendered
                    commands.Add(new TableCellRenderingCommand()
                    {
                        Cell = cell,
                        Measurement = cellSize,
                        Size = new Size(availableWidth, cellSize.Height),
                        Offset = new Position(columnOffsets[cell.Column - 1], topOffset)
                    });
                }

                if (!commands.Any())
                    return commands;

                var maxRow = commands.Select(x => x.Cell).Max(x => x.Row + x.RowSpan);

                foreach (var row in Enumerable.Range(CurrentRow, maxRow - CurrentRow))
                    rowBottomOffsets[row] = Math.Max(rowBottomOffsets[row - 1], rowBottomOffsets[row]);   

                AdjustCellSizes(commands, rowBottomOffsets);
                
                // corner case: reject cell if other cells within the same row are rejected
                return commands.Where(x => x.Cell.Row <= maxRenderingRow).ToList();
            }
            
            // corner sase: if two cells end up on the same row (a.Row + a.RowSpan = b.Row + b.RowSpan),
            // bottom edges of their bounding boxes should be at the same level
            static void AdjustCellSizes(ICollection<TableCellRenderingCommand> commands, DynamicDictionary<int, float> rowBottomOffsets)
            {
                foreach (var command in commands)
                {
                    var lastRow = command.Cell.Row + command.Cell.RowSpan - 1;
                    var height = rowBottomOffsets[lastRow] - command.Offset.Y;
                    
                    command.Size = new Size(command.Size.Width, height);
                    command.Offset = new Position(command.Offset.X, rowBottomOffsets[command.Cell.Row - 1]);
                }
            }
            
            // corner sase: all cells, that are last ones in their respective columns, should take all remaining space
            static void AdjustLastCellSizes(float tableHeight, ICollection<TableCellRenderingCommand> commands)
            {
                var columnsCount = commands.Select(x => x.Cell).Max(x => x.Column + x.ColumnSpan - 1);
                
                foreach (var column in Enumerable.Range(1, columnsCount))
                {
                    var lastCellInColumn = commands
                        .Where(x => x.Cell.Column <= column && column < x.Cell.Column + x.Cell.ColumnSpan)
                        .OrderByDescending(x => x.Cell.Row + x.Cell.RowSpan)
                        .FirstOrDefault();
                
                    if (lastCellInColumn == null)
                        continue;
                
                    lastCellInColumn.Size = new Size(lastCellInColumn.Size.Width, tableHeight - lastCellInColumn.Offset.Y);
                }
            }

            float GetCellWidth(TableCell cell)
            {
                return columnOffsets[cell.Column + cell.ColumnSpan - 1] - columnOffsets[cell.Column - 1];
            }
        }
    }
}