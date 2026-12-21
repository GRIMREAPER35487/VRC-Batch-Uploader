// Unity's Mono networking (which the VRChat SDK's HttpClient runs on) allows only 2 connections per
// server at once, so a third upload side by side would wait for one of the other two. This raises it.

using System;
using System.Collections;
using System.Net;
using System.Reflection;

namespace Synthos.BatchUploader
{
    internal static class ConnectionLimits
    {
        /// <summary>
        /// Raises the per-server connection limit for new connections and for every server already
        /// connected to this session (the VRChat API's and the file host's are usually among them).
        /// Returns how many existing servers were raised.
        /// </summary>
        public static int Raise(int limit)
        {
            if (ServicePointManager.DefaultConnectionLimit < limit) ServicePointManager.DefaultConnectionLimit = limit;
            int raised = 0;
            foreach (var f in typeof(ServicePointManager).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            {
                object table;
                try { table = f.GetValue(null); } catch (Exception) { continue; }
                if (!(table is IEnumerable items) || table is string) continue;
                foreach (var item in items)
                {
                    var sp = item as ServicePoint ?? item?.GetType().GetProperty("Value")?.GetValue(item) as ServicePoint;
                    if (sp != null && sp.ConnectionLimit < limit) { sp.ConnectionLimit = limit; raised++; }
                }
            }
            // The VRChat API's own server, made now if it isn't there yet so it gets the new limit either way
            var api = ServicePointManager.FindServicePoint(new Uri("https://api.vrchat.cloud/api/1/"));
            if (api.ConnectionLimit < limit) { api.ConnectionLimit = limit; raised++; }
            return raised;
        }
    }
}
