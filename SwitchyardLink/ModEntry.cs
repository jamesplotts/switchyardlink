using Railroader.Modding;
using UnityEngine;

namespace SwitchyardLink
{
    // Entry point for Railroader's built-in mod loader (0.6+).
    public sealed class ModEntry : IModEntryPoint
    {
        internal static IModLogger Log;
        private GameObject _host;

        public void OnModLoad(IModContext context)
        {
            Log = context.Log;
            _host = new GameObject("SwitchyardLink");
            Object.DontDestroyOnLoad(_host);
            Link link = _host.AddComponent<Link>();
            _host.AddComponent<Panel>().Link = link;
        }

        public void OnModUnload()
        {
            if (_host != null)
                Object.Destroy(_host);
            _host = null;
            Log = null;
        }
    }
}
