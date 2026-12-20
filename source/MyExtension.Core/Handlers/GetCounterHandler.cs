using MediatR;
using MyExtension.Core.Contracts;

namespace MyExtension.Core.Handlers;

public class GetCounterHandler(Counter counter) : IRequestHandler<GetCounterRequest, int>
{
    public Task<int> Handle(GetCounterRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(counter.Value);
}
