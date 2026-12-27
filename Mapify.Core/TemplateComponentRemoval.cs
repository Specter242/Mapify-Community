using System;
using System.Collections.Generic;
using System.Linq;

namespace Mapify.Core
{
    /// <summary>
    /// Removes unwanted components from ONE object, dependents before their requirements.
    /// Native destruction and RequireComponent reflection belong to the Unity adapter.
    /// </summary>
    public static class TemplateComponentRemoval
    {
        public static void Remove<T>(IReadOnlyList<T> components, Func<T, Type> typeOf,
            Func<T, bool> shouldRemove, Func<Type, IEnumerable<Type>> requirements,
            Func<T, bool> isAlive, Action<T> destroy, Action<T> removed, Action<T, Exception> failed) where T : class
        {
            var pending = components.Where(c => isAlive(c) && shouldRemove(c)).ToList();
            while (pending.Count != 0)
            {
                bool progressed = false;
                foreach (T candidate in pending.ToArray())
                {
                    if (!isAlive(candidate)) { pending.Remove(candidate); progressed = true; continue; }
                    Type candidateType = typeOf(candidate);
                    // Include preserved components and failed removals as dependents. Never
                    // destroy a required component out from under one that is still alive.
                    bool required = components.Any(other => !ReferenceEquals(other, candidate) && isAlive(other)
                        && requirements(typeOf(other)).Any(r => r.IsAssignableFrom(candidateType)
                            && !components.Any(provider => !ReferenceEquals(provider, candidate) && isAlive(provider)
                                && r.IsAssignableFrom(typeOf(provider)))));
                    if (required) continue;
                    pending.Remove(candidate);
                    progressed = true;
                    bool reportedFailure = false;
                    try { destroy(candidate); }
                    catch (Exception error) { reportedFailure = true; failed(candidate, error); }
                    if (!isAlive(candidate)) removed(candidate);
                    else if (!reportedFailure) failed(candidate, new InvalidOperationException("Component survived template cleanup"));
                }
                if (progressed) continue;
                foreach (T candidate in pending)
                    failed(candidate, new InvalidOperationException("Template component is still required by a live component (dependency cycle or preserved/failed dependent)"));
                break;
            }
        }
    }
}
