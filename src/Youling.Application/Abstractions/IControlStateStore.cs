using Youling.Application.Policy;

namespace Youling.Application.Abstractions;

public interface IControlStateStore
{
    ValueTask<PetControlState?> LoadAsync(CancellationToken cancellationToken);

    ValueTask SaveAsync(PetControlState state, CancellationToken cancellationToken);
}

