using System;
using System.Reflection;
using Game.Common;
using Unity.Entities;

namespace CityStockMarket
{
    internal sealed class ChirperBridge
    {
        private bool resolved;
        private MethodInfo post;
        private object businessNews;

        internal bool Available
        {
            get
            {
                if (!resolved)
                    Resolve();
                return post != null;
            }
        }

        private void Resolve()
        {
            resolved = true;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type api = assembly.GetType("CustomChirps.Systems.CustomChirpApiSystem");
                if (api == null) continue;

                Type department = assembly.GetType("CustomChirps.Systems.DepartmentAccount");
                if (department == null || !department.IsEnum || !Enum.IsDefined(department, "BusinessNews"))
                    break;
                post = api.GetMethod("PostChirp", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(string), department, typeof(Entity), typeof(string) }, null);
                if (post == null) break;
                businessNews = Enum.Parse(department, "BusinessNews");
                return;
            }
            Mod.Log.Info("未检测到兼容的 Custom Chirps 接口，股市快讯可在看板内查看。");
        }

        internal void Publish(MarketHeadline headline, EntityManager entityManager)
        {
            if (post == null || headline == null) return;
            string sender = !string.IsNullOrWhiteSpace(headline.SenderName)
                ? headline.SenderName
                : MarketText.Get("城市财经", "City Finance");
            Entity target = headline.SenderEntity != Entity.Null &&
                entityManager.Exists(headline.SenderEntity) &&
                !entityManager.HasComponent<Deleted>(headline.SenderEntity)
                ? headline.SenderEntity
                : Entity.Null;
            try
            {
                post.Invoke(null, new object[] { headline.Text, businessNews, target, sender });
            }
            catch (Exception exception)
            {
                if (target != Entity.Null)
                {
                    try
                    {
                        post.Invoke(null, new object[] { headline.Text, businessNews, Entity.Null, sender });
                        return;
                    }
                    catch
                    {
                    }
                }
                // 依赖接口失败时停止本次游戏会话的同步，主市场仍可继续运行。
                post = null;
                Mod.Log.Warn($"股市微谈同步已暂停：{exception.GetBaseException().Message}");
            }
        }
    }
}
