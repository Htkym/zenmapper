using System.Runtime.CompilerServices;
using global::ZenValidation;

namespace ZenMapper.ZenValidation;

/// <summary>Looks up the name assigned to a generated property bit.</summary>
public delegate bool MemberNameLookup(ushort memberId, out string? memberName);

/// <summary>Binds a validator to one destination member layout.</summary>
public sealed class PatchValidationBridge<TModel>
{
    private static class Bindings<TKey> where TKey : class
    {
        private static readonly ConditionalWeakTable<IValidator<TModel>, ConditionalWeakTable<TKey, PatchValidationBridge<TModel>>> Validators = new();

        public static ConditionalWeakTable<TKey, PatchValidationBridge<TModel>> For(IValidator<TModel> validator)
            => Validators.GetOrAdd(validator, static _ => new());
    }

    internal static PatchValidationBridge<TModel> Bind(IValidator<TModel> validator, MemberNameLookup lookup)
        => Bindings<MemberNameLookup>.For(validator).GetOrAdd(lookup, static (key, rules) => new(rules, key), validator);

    internal static PatchValidationBridge<TModel> Bind<TPatch>(IValidator<TModel> validator, IGuardedPatcher<TPatch, TModel> patcher)
        => Bindings<IGuardedPatcher<TPatch, TModel>>.For(validator)
            .GetOrAdd(patcher, static (key, rules) => new(rules, key.TryGetMemberName), validator);

    private readonly IValidator<TModel> _validator;
    private readonly PropertyMask _known;
    private readonly ushort[]? _remap;

    /// <summary>Compares names and prepares a translation table for reordered properties.</summary>
    public PatchValidationBridge(IValidator<TModel> validator, MemberNameLookup mapperLookup)
    {
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(mapperLookup);
        _validator = validator;
        for (ushort bit = 0; bit < 128; bit++)
        {
            var id = PatchValidationBridge.Resolve(bit, validator, mapperLookup);
            if (id >= 128) continue;
            _known |= PropertyMask.FromBit(bit);
            if (bit == id) continue;
            _remap ??= new ushort[128];
            _remap[bit] = (ushort)(id + 1);
        }
    }

    /// <summary>Translates known bits and requests full validation for an unknown or saturated mask.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public PropertyMask ToPropertyMask(PatchMask<TModel> mask)
    {
        if (mask.Overflowed || ((mask.Low & ~_known.Low) | (mask.High & ~_known.High)) != 0) return PropertyMask.All;
        return _remap is null ? new PropertyMask(mask.Low, mask.High) : Remap(mask, _remap);
    }

    private static PropertyMask Remap(PatchMask<TModel> mask, ushort[] remap)
    {
        var result = PropertyMask.None;
        foreach (var bit in mask)
        {
            var entry = remap[bit];
            result |= PropertyMask.FromBit(entry == 0 ? bit : (ushort)(entry - 1));
        }
        return result;
    }

    /// <summary>Validates the affected rules and skips an empty mask.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValidationResult Validate(in TModel model, PatchMask<TModel> mask)
        => PatchValidationBridge.Validate(in model, _validator, ToPropertyMask(mask));
}

/// <summary>Converts masks for validators whose layout is known at runtime.</summary>
public static class PatchValidationBridge
{
    /// <summary>Requests full validation when a nonempty mask cannot be aligned by name.</summary>
    public static PropertyMask ToPropertyMask<TModel>(PatchMask<TModel> patchMask, IValidator<TModel> validator, MemberNameLookup? mapperLookup = null)
    {
        if (patchMask.IsEmpty) return PropertyMask.None;
        if (mapperLookup is null || patchMask.Overflowed) return PropertyMask.All;
        return PatchValidationBridge<TModel>.Bind(validator, mapperLookup).ToPropertyMask(patchMask);
    }

    internal static ushort Resolve<TModel>(ushort bit, IValidator<TModel> validator, MemberNameLookup lookup)
    {
        if (!lookup(bit, out var name) || string.IsNullOrEmpty(name)) return ushort.MaxValue;
        if (validator.TryGetPropertyName(bit, out var current) && name == current) return bit;
        return validator.TryGetPropertyToken(name, out var token) && token.Name == name
            && validator.TryGetPropertyName(token.Id, out var resolved) && name == resolved
            ? token.Id : ushort.MaxValue;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ValidationResult Validate<TModel>(in TModel model, IValidator<TModel> validator, PropertyMask changed)
    {
        if (changed == PropertyMask.None) return ValidationResult.Valid;
        var affected = changed == PropertyMask.All ? PropertyMask.All : validator.GetAffectedMask(changed);
        return affected == PropertyMask.All ? validator.Validate(in model) : validator.ValidateMask(in model, affected);
    }
}
