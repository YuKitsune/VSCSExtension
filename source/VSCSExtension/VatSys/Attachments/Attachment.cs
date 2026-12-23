using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace VSCSExtension.VatSys.Attachments;

/// <summary>Something attached to vatSys that needs looking after regularly while it is attached.</summary>
interface ITickable
{
    void Tick();
}

/// <summary>One attachment to a vatSys object, kept on whichever one vatSys has now.</summary>
interface IAttachment : IDisposable
{
    /// <summary>Moves to vatSys's current object if it has replaced it, and ticks what is attached. Call regularly.</summary>
    void Tick();
}

/// <summary>
/// Keeps something attached to vatSys's current <typeparamref name="T"/>. vatSys replaces its audio objects when it
/// restarts its audio or reconnects (AFV, or Mumble with the MumbleReconnect plugin), and an attachment left on the old
/// one hears and plays nothing. Each tick finds the current one: when it is a different one, this detaches from the old
/// and attaches to the new.
/// </summary>
/// <remarks>
/// Objects are compared with their own equality, which for vatSys's is the same object. An attach that fails is logged,
/// and is not tried again on that object. Not thread-safe: tick and dispose it from one place at a time.
/// </remarks>
/// <param name="name">What it attaches, for the log.</param>
/// <param name="find">vatSys's current object, or null when there is none (or it should not be attached now).</param>
/// <param name="attach">Attaches to an object. Disposing what it returns detaches. Ticked too if it is <see cref="ITickable"/>.</param>
/// <param name="logger">Where diagnostics go.</param>
sealed class Attachment<T>(string name, Func<T?> find, Func<T, IDisposable> attach, ILogger logger) : IAttachment
    where T : class
{
    T? _target;
    IDisposable? _attached;

    public void Tick()
    {
        T? current;
        try
        {
            current = find();
        }
        catch (Exception ex)
        {
            logger.LogWarning("finding {Name} failed: {Error}", name, ex.GetType().Name);
            current = null;
        }

        if (!EqualityComparer<T?>.Default.Equals(current, _target))
        {
            Detach();
            _target = current;
            if (current is not null)
            {
                Attach(current);
            }
        }

        if (_attached is ITickable tickable)
        {
            try
            {
                tickable.Tick();
            }
            catch (Exception ex)
            {
                logger.LogWarning("{Name} tick failed: {Error}", name, ex.GetType().Name);
            }
        }
    }

    void Attach(T target)
    {
        try
        {
            _attached = attach(target);
            logger.LogInformation("attached {Name}", name);
        }
        catch (Exception ex)
        {
            logger.LogWarning("attaching {Name} failed: {Error}", name, (ex.InnerException ?? ex).GetType().Name);
        }
    }

    void Detach()
    {
        var attached = _attached;
        _attached = null;
        _target = null;
        if (attached is null)
        {
            return;
        }

        try
        {
            attached.Dispose();
        }
        catch (Exception ex)
        {
            logger.LogWarning("detaching {Name} failed: {Error}", name, ex.GetType().Name);
        }
    }

    public void Dispose() => Detach();
}

/// <summary>Runs an action when disposed: what an attach returns to undo itself.</summary>
sealed class Detacher(Action detach) : IDisposable
{
    Action? _detach = detach;

    public void Dispose()
    {
        var detach = _detach;
        _detach = null;
        detach?.Invoke();
    }
}
