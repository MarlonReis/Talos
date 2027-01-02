using System.Collections.Immutable;
using System.Globalization;

namespace TalosStep;

/// <summary>
/// One value that a sentence of the feature file gives to its step: what <c>{string}</c> or <c>{int}</c> stands for, or a cell of a table.
/// Use it directly where a text or a whole number is expected.
/// </summary>
/// <example>
/// The same kind of value as a text and as a number.
/// <code language="csharp">
/// steps
///     .Given("the coupon is {string}", (screen, coupon) => screen.Fill("#Coupon", coupon))
///     .When("I scroll the list to {int} percent", (screen, percent) => screen.Scroll("#Orders", percent));
/// </code>
/// </example>
public sealed class StepValue
{
    /// <summary>The text as written in the feature file, without its quotation marks.</summary>
    private readonly string _text;

    /// <summary>Creates a value.</summary>
    /// <param name="text">The text, without its quotation marks.</param>
    internal StepValue(string text)=>_text=text;

    /// <summary>The value as a text.</summary>
    /// <param name="value">The value of the sentence.</param>
    /// <returns>The text, without its quotation marks.</returns>
    public static implicit operator string(StepValue value)=>value._text;

    /// <summary>The value as a whole number.</summary>
    /// <param name="value">The value of the sentence.</param>
    /// <returns>The number.</returns>
    /// <exception cref="FormatException">The text is not a whole number.</exception>
    public static implicit operator int(StepValue value)=>
        int.TryParse(value._text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out int number) ? number
            : throw new FormatException($"\"{value._text}\" is not a whole number that fits.");

    /// <summary>The value as a text.</summary>
    /// <returns>The text, without its quotation marks.</returns>
    public override string ToString()=>_text;
}

/// <summary>One row of the table below a step. Read a cell by the name of its column.</summary>
/// <example>
/// Check one message for each row.
/// <code language="csharp">
/// steps.ThenEachRow("I see the messages", (screen, row) => screen.ShouldDisplay(row["message"]));
/// </code>
/// </example>
public sealed class StepRow
{
    /// <summary>The names of the columns, from the first row of the table.</summary>
    private readonly ImmutableArray<string> _columns;
    /// <summary>The cells of this row.</summary>
    private readonly ImmutableArray<string> _cells;

    /// <summary>Creates a row.</summary>
    /// <param name="columns">The names of the columns.</param>
    /// <param name="cells">The cells, one for each column.</param>
    internal StepRow(ImmutableArray<string> columns,ImmutableArray<string> cells)=>(_columns,_cells)=(columns,cells);

    /// <summary>Reads one cell.</summary>
    /// <param name="column">The name of the column, as written in the first row of the table.</param>
    /// <returns>The value of the cell.</returns>
    /// <exception cref="FormatException">The table has no column with this name.</exception>
    public StepValue this[string column]
    {
        get
        {
            int index=_columns.IndexOf(column);
            return index>=0 ? new(_cells[index])
                : throw new FormatException($"The table has no column \"{column}\". Its columns are: {string.Join(", ",_columns)}.");
        }
    }
}
