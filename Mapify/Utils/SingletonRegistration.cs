using System;
using System.Reflection;
using DV.Utils;

namespace Mapify.Utils
{
    internal static class SingletonRegistration
    {
        /// <summary>Detach a template without running an uninitialized component's destruction logic.</summary>
        public static void Release(__SingletonBehaviourBase instance)
        {
            for (Type type = instance.GetType(); type != null; type = type.BaseType)
            {
                if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(SingletonBehaviour<>))
                    continue;
                FieldInfo field = type.GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    ?? throw new MissingFieldException(type.FullName, "_instance");
                // A template must never clear the registration of a live clone.
                if (ReferenceEquals(field.GetValue(null), instance)) field.SetValue(null, null);
                return;
            }
        }
    }
}
