using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using DV.TimeKeeping;
using HarmonyLib;
using UnityEngine;

namespace Mapify.Map
{
    /// <summary>
    ///     Keeps the session scene's calendar provider from giving up on a custom map's weather.
    /// </summary>
    /// <remarks>
    ///     <c>CalendarProviderDV.Start</c> polls for the weather every half second and gives up after
    ///     five seconds with "Couldn't find WeatherDriver, calendars won't work". On the stock map the
    ///     game content scene brings the weather in time; a custom map's weather is the copied stock
    ///     service, which wakes only after the stock scenes are harvested. The provider's wait is
    ///     stopped at the start of the load and run again once the copied weather is awake. Only
    ///     providers stopped here are restarted, so none waits twice.
    /// </remarks>
    public static class SessionCalendars
    {
        private static readonly FieldInfo manager = AccessTools.Field(typeof(CalendarProviderDV), "manager");
        private static readonly MethodInfo start = AccessTools.Method(typeof(CalendarProviderDV), "Start");
        private static readonly List<CalendarProviderDV> paused = new List<CalendarProviderDV>();

        /// <summary>
        ///     Stops every calendar provider still waiting for the weather. Call once the session
        ///     scene's Start methods have run and before their five seconds are up.
        /// </summary>
        public static void Pause()
        {
            paused.Clear();
            foreach (CalendarProviderDV calendar in Object.FindObjectsOfType<CalendarProviderDV>())
            {
                if (manager.GetValue(calendar) as Object) continue;
                calendar.StopAllCoroutines();
                paused.Add(calendar);
            }
            if (paused.Count > 0)
                Mapify.LogDebug($"Paused {paused.Count} calendar provider(s) until the map's weather wakes");
        }

        /// <summary>Starts the stopped providers' wait again; the copied weather is awake by now.</summary>
        public static void Resume()
        {
            foreach (CalendarProviderDV calendar in paused)
            {
                if (calendar && start.Invoke(calendar, null) is IEnumerator wait)
                    calendar.StartCoroutine(wait);
            }
            paused.Clear();
        }
    }
}
