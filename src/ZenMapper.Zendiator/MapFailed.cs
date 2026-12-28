namespace ZenMapper.Zendiator;

/// <summary>Carries a failed mapping in a typed response union.</summary>
public sealed class MapFailed<TDestination>(MapResult<TDestination> result)
    : global::Zendiator.IValidationErrors
{
    private IReadOnlyDictionary<string, string[]>? _errors;

    /// <summary>Gets the failed conversion and its tokens.</summary>
    public MapResult<TDestination> Result { get; } = result.IsSuccess
        ? throw new ArgumentException("A failed mapping must contain an error.", nameof(result))
        : result;

    /// <summary>Formats and caches messages by path on first access.</summary>
    public IReadOnlyDictionary<string, string[]> Errors => _errors ??= Result.ToErrorDictionary();
}
