using VSCSExtension.Core.Session.Messages;

namespace VSCSExtension.Core.Session;

/// <summary>Who the controller is on the network. A provider publishes <see cref="SessionChanged"/>.</summary>
public interface ISessionProvider
{
    SessionInfo GetSession();
}
