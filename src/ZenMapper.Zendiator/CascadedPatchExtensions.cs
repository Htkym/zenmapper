using global::Zendiator;

namespace ZenMapper.Zendiator;

/// <summary>Builds an event from the accepted entity and its typed changes.</summary>
public delegate TEvent PatchEventFactory<TModel, out TEvent>(in TModel entity, PatchMask<TModel> changedMask);

/// <summary>Creates responses and optional messages for Zendiator transaction handling.</summary>
public static class CascadedPatchExtensions
{
    /// <summary>Includes a reference event only when a member changed.</summary>
    public static Cascaded<TResponse, TEvent> ToCascaded<TModel, TResponse, TEvent>(
        this PatchResult<TModel> patchResult, in TModel committedEntity, IMapper mapper, PatchEventFactory<TModel, TEvent> eventFactory)
        where TEvent : class
        => new(mapper.Map<TModel, TResponse>(in committedEntity),
            patchResult.HasChanges ? eventFactory(in committedEntity, patchResult.Mask) : null);

    /// <summary>Uses a nullable value event to represent unchanged patches.</summary>
    public static Cascaded<TResponse, TEvent?> ToCascadedValue<TModel, TResponse, TEvent>(
        this PatchResult<TModel> patchResult, in TModel committedEntity, IMapper mapper, PatchEventFactory<TModel, TEvent> eventFactory)
        where TEvent : struct
        => new(mapper.Map<TModel, TResponse>(in committedEntity),
            patchResult.HasChanges ? eventFactory(in committedEntity, patchResult.Mask) : null);

    /// <summary>Creates separate outbox and notification messages for a nonempty patch.</summary>
    public static Cascaded<TResponse, TOutbox, TEvent> ToCascaded<TModel, TResponse, TOutbox, TEvent>(
        this PatchResult<TModel> patchResult, in TModel committedEntity, IMapper mapper,
        PatchEventFactory<TModel, TOutbox> outboxFactory, PatchEventFactory<TModel, TEvent> eventFactory)
        where TOutbox : class
        where TEvent : class, INotification
    {
        var response = mapper.Map<TModel, TResponse>(in committedEntity);
        if (!patchResult.HasChanges) return new(response, null, null);
        return new(response, outboxFactory(in committedEntity, patchResult.Mask), eventFactory(in committedEntity, patchResult.Mask));
    }
}
