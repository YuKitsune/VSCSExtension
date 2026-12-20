using MediatR;
using MyExtension.Core.Contracts;

namespace MyExtension.Core.Handlers;

public class IncrementCounterHandler(Counter counter) : IRequestHandler<IncrementCounterRequest, int>
{
    public Task<int> Handle(IncrementCounterRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(counter.Increment());
}
