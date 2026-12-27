using System;
using System.Collections.Generic;

namespace Mapify.Core
{
    /// <summary>
    ///     Vanilla templates harvested for one map session. Every registered template is owned by
    ///     the session: an object moved out of its unloading source scene, or a private copy of a
    ///     shared asset. A shared asset is never registered, because later scene loads in the same
    ///     process still reference it; clearing the registry must not destroy or alter it.
    /// </summary>
    public sealed class TemplateRegistry<TKey, TObject> where TObject : class
    {
        private readonly Dictionary<TKey, TObject> templates = new Dictionary<TKey, TObject>();

        public IEnumerable<TKey> Keys => templates.Keys;

        public int Count => templates.Count;

        public TObject this[TKey key] => templates[key];

        public bool Contains(TKey key) => templates.ContainsKey(key);

        public bool IsTemplate(TObject candidate)
        {
            foreach (TObject template in templates.Values)
                if (ReferenceEquals(template, candidate)) return true;
            return false;
        }

        /// <summary>Registers the first template for <paramref name="key" />.</summary>
        /// <param name="source">A harvested scene object, or a shared asset that scene objects reference.</param>
        /// <param name="sourceIsSharedAsset">True when <paramref name="source" /> belongs to no scene.</param>
        /// <param name="copySharedAsset">Creates an owned copy without modifying the shared asset.</param>
        /// <returns>The registered template, or null when <paramref name="key" /> already has one.</returns>
        public TObject Register(TKey key, TObject source, bool sourceIsSharedAsset, Func<TObject, TObject> copySharedAsset)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (copySharedAsset == null) throw new ArgumentNullException(nameof(copySharedAsset));
            if (templates.ContainsKey(key)) return null;

            TObject template = source;
            if (sourceIsSharedAsset)
            {
                template = copySharedAsset(source);
                if (template == null || ReferenceEquals(template, source))
                    throw new InvalidOperationException($"Shared asset for template {key} was not copied");
            }
            templates.Add(key, template);
            return template;
        }

        /// <summary>
        ///     Empties the registry and destroys every template that is still alive. A failed
        ///     destruction does not stop the others; failures are returned to the caller.
        /// </summary>
        public IReadOnlyList<Exception> Clear(Func<TObject, bool> isAlive, Action<TObject> destroy)
        {
            if (isAlive == null) throw new ArgumentNullException(nameof(isAlive));
            if (destroy == null) throw new ArgumentNullException(nameof(destroy));

            var owned = new List<TObject>(templates.Values);
            templates.Clear();
            var failures = new List<Exception>();
            foreach (TObject template in owned)
            {
                try
                {
                    if (isAlive(template)) destroy(template);
                }
                catch (Exception error)
                {
                    failures.Add(error);
                }
            }
            return failures;
        }
    }
}
