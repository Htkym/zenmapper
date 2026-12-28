using System.Runtime.CompilerServices;
using global::ZenValidation;

namespace ZenMapper.ZenValidation;

/// <summary>Combines validation with the changes kept on the destination.</summary>
public readonly record struct ValidatedPatchOutcome<TModel>(PatchResult<TModel> Patch, ValidationResult Validation)
{
    /// <summary>Indicates whether validation accepted the patch.</summary>
    public bool IsValid => Validation.IsValid;
    /// <summary>Indicates whether a change remained after validation.</summary>
    public bool HasChanges => Patch.HasChanges;
}

/// <summary>Connects typed maps with ZenValidation rules.</summary>
public static class ZenValidatedMapperExtensions
{
    /// <summary>Validates the input and maps only accepted values.</summary>
    public static (ValidationResult Validation, TDestination? Value) ValidateAndMap<TSource, TDestination>(
        this IMapper mapper, in TSource source, IValidator<TSource> sourceValidator)
    {
        var result = sourceValidator.Validate(in source);
        return (result, result.IsValid ? mapper.Map<TSource, TDestination>(in source) : default);
    }

    /// <summary>Maps the input and returns a value only when the destination is valid.</summary>
    public static (ValidationResult Validation, TDestination? Value) MapAndValidate<TSource, TDestination>(
        this IMapper mapper, in TSource source, IValidator<TDestination> destinationValidator)
    {
        var value = mapper.Map<TSource, TDestination>(in source);
        var result = destinationValidator.Validate(in value);
        return (result, result.IsValid ? value : default);
    }

    /// <summary>Checks affected rules and restores the model on failure. Supply both snapshot callbacks or neither.</summary>
    public static ValidatedPatchOutcome<TModel> PatchAndValidate<TPatch, TModel>(
        this IMapper mapper, in TPatch patchRequest, TModel target, IValidator<TModel> modelValidator,
        Func<TModel, TModel>? snapshotFactory = null, Action<TModel, TModel>? restoreSnapshot = null,
        MemberNameLookup? memberLookup = null)
    {
        ArgumentNullException.ThrowIfNull(modelValidator);
        if ((snapshotFactory is null) != (restoreSnapshot is null))
            throw new ArgumentException("Supply both snapshotFactory and restoreSnapshot.");
        var bridge = memberLookup is null && mapper is IGuardedPatcher<TPatch, TModel> patcher
            ? PatchValidationBridge<TModel>.Bind(modelValidator, patcher)
            : PatchValidationBridge<TModel>.Bind(modelValidator, memberLookup ?? Unknown);
        if (snapshotFactory is null)
            return mapper.PatchAndValidate(in patchRequest, target, bridge);

        var backup = snapshotFactory(target);
        if (backup is null || ReferenceEquals(backup, target))
            throw new InvalidOperationException("A snapshot must be independent of the patch target.");
        var accepted = false;
        try
        {
            var patch = mapper.Patch(in patchRequest, target);
            var validation = bridge.Validate(in target, patch.Mask);
            accepted = validation.IsValid;
            return new(accepted ? patch : default, validation);
        }
        finally
        {
            if (!accepted) restoreSnapshot!(backup, target);
        }
    }

    /// <summary>Reuses a prepared binding and the generated rollback path.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValidatedPatchOutcome<TModel> PatchAndValidate<TPatch, TModel>(
        this IMapper mapper, in TPatch patchRequest, TModel target, PatchValidationBridge<TModel> bridge)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        if (mapper is not IGuardedPatcher<TPatch, TModel> patcher)
            throw new InvalidOperationException("Use a generated patcher or supply snapshotFactory and restoreSnapshot.");
        var guard = new Guard<TModel>(bridge);
        var result = patcher.Patch(in patchRequest, target, ref guard);
        return new(result, guard.Validation);
    }

    private static bool Unknown(ushort memberId, out string? name)
    {
        name = null;
        return false;
    }

    private struct Guard<TModel>(PatchValidationBridge<TModel> bridge) : IPatchGuard<TModel>
    {
        public ValidationResult Validation { get; private set; }

        public bool Accept(TModel destination, PatchMask<TModel> mask)
        {
            Validation = bridge.Validate(in destination, mask);
            return Validation.IsValid;
        }
    }
}
