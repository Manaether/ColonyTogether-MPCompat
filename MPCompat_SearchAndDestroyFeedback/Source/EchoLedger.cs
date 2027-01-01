using System;
using System.Collections.Generic;
using System.Linq;

namespace MPCompat_SearchAndDestroyFeedback
{
    internal sealed class EchoLedger
    {
        private const long TimeoutMs=5000;
        private sealed class Echo
        {
            internal string Request;
            internal bool Desired, Acknowledged;
            internal long ExpiresAt;
        }
        private object game;
        private int player, colony;
        private readonly Dictionary<int,Echo> values = new();
        internal int Count => values.Count;

        internal void Scope(object current,int actor,bool client,long now, int currentColony)
        {
            if (!client || current==null || !ReferenceEquals(game,current) || actor!=player || colony!=currentColony)
            {values.Clear(); game=client?current:null;player=actor;colony=currentColony;}
            foreach (var id in values.Where(p=>now>=p.Value.ExpiresAt).Select(p=>p.Key).ToArray())
                values.Remove(id);
        }

        internal void Sent(int pawn,string request,bool desired,long now)
        {
            if (game==null || string.IsNullOrEmpty(request)) return;
            if (values.TryGetValue(pawn,out var old) && old.Request==request) return;
            if (values.Count>=512 && !values.ContainsKey(pawn)) return;
            values[pawn]=new Echo{Request=request,Desired=desired,ExpiresAt=now+TimeoutMs};
        }

        internal bool? Shown(int pawn,bool actual)
        {
            if (!values.TryGetValue(pawn,out var echo)) return null;
            if (echo.Acknowledged && actual==echo.Desired)
            {values.Remove(pawn);return null;}
            return echo.Desired;
        }

        internal void Answer(string request,bool accepted,long received)
        {
            foreach (var pair in values.Where(p=>p.Value.Request==request).ToArray())
            {
                if (!accepted || received<0) values.Remove(pair.Key);
                else pair.Value.Acknowledged=true;
            }
        }

        internal void Reset(){values.Clear();game=null;}
    }
}
