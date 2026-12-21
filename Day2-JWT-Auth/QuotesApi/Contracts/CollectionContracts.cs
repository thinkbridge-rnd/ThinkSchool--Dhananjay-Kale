namespace QuotesApi.Contracts;

// public sealed record CreateCollectionRequest(
//     string Name,
//     int OwnerId
// );
public sealed record CreateCollectionRequest(
    [property: System.ComponentModel.DataAnnotations.Required] string Name
);

public sealed record AddCollectionItemRequest(
    int QuoteId
);

public sealed record CollectionItemResponse(
    int QuoteId,
    DateTime AddedAt
);

public sealed record CollectionResponse(
    int Id,
    string Name,
    int OwnerId,
    IReadOnlyCollection<CollectionItemResponse> Items
);