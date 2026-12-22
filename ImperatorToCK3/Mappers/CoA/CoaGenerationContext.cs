namespace ImperatorToCK3.Mappers.CoA;

internal sealed class CoaGenerationContext {
	public string? CultureGroup { get; init; }
	public string? PrimaryCulture { get; init; }
	public string? Religion { get; init; }
	public CoaColor PrimaryColor { get; init; } = new(0, 0, 0, true);
	public CoaColor? Color1 { get; init; }
	public CoaColor? Color2 { get; init; }
	public CoaColor? Color3 { get; init; }
}
