using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace SimpleAgent.Hosting;

/// <summary>Reads complete cell values from the retained part of an addressed range or a row matrix.</summary>
internal static class WorkTableCells
{
    internal static ImmutableArray<string> Read(string excerpt, bool truncated)
    {
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(excerpt), !truncated, default);
            var cells = ImmutableArray.CreateBuilder<string>();
            if (!reader.Read() || reader.TokenType is not (JsonTokenType.StartArray or JsonTokenType.StartObject))
            {
                return [];
            }
            bool addressed = reader.TokenType == JsonTokenType.StartObject;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.String)
                {
                    if (reader.CurrentDepth != (addressed ? 1 : MATRIX_CELL_DEPTH))
                    {
                        return [];
                    }
                    cells.Add(reader.GetString()!);
                }
                else if (reader.TokenType is not (JsonTokenType.EndObject or JsonTokenType.EndArray)
                    && !(addressed && reader.TokenType == JsonTokenType.PropertyName)
                    && !(!addressed && reader.TokenType == JsonTokenType.StartArray && reader.CurrentDepth == 1))
                {
                    return [];
                }
            }
            return cells.ToImmutable();
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    private const int MATRIX_CELL_DEPTH = 2;
}
