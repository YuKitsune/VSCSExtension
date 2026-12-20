using MediatR;
using VSCSExtension.Core.Contracts;

namespace VSCSExtension.Core.Handlers;

public class IncrementCounterHandler(Counter counter) : IRequestHandler<IncrementCounterRequest, int>
{
    public Task<int> Handle(IncrementCounterRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(counter.Increment());
}
