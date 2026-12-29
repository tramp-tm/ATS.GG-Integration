using Eremite.Model.State;

namespace Eremite.Model.State
{
    public class TimedGoodsEffectState { public string model; public int contextId; public float nextTick; }
}
namespace Eremite.Services
{
    public class GameTimeService { public float Time; }
    public class StorageService
    {
        public int Grants;
        private void UpdateGoodsToAdd(TimedGoodsEffectState record) { Grants++; record.nextTick += 60; }
    }
}
namespace Eremite.Model
{
    public class GoodModel : CatalogTarget { }
    public class WaterModel { public GoodModel good; }
    public class GoodRef { public GoodModel good; public int amount; }
}
namespace Eremite.Model.Effects
{
    public class GoodsPerMinEffectModel : EffectModel
    {
        public GoodRef good;
        private static Services.GameServices ServicesNow => Controller.GameController.Instance.GameServices;
        public override void OnApply(EffectContextType type, string model, int id) =>
            ServicesNow.StateService.Effects.goodsPerMin.Add(new() { model = Name, contextId = id, nextTick = ServicesNow.GameTimeService.Time + 60 });
        public override void OnRemove(EffectContextType type, string model, int id) =>
            ServicesNow.StateService.Effects.goodsPerMin.RemoveAll(r => r.model == Name);
    }
    public class WaterPerMinEffectModel : EffectModel
    {
        public WaterModel water; public int amount; public float interval;
        private static Services.GameServices ServicesNow => Controller.GameController.Instance.GameServices;
        public override void OnApply(EffectContextType type, string model, int id) =>
            ServicesNow.StateService.Effects.waterPerMinute.Add(new() { model = Name, contextId = id, nextTick = ServicesNow.GameTimeService.Time + interval });
        public override void OnRemove(EffectContextType type, string model, int id) =>
            ServicesNow.StateService.Effects.waterPerMinute.RemoveAll(r => r.model == Name);
    }
    public class RemoveGoodsInTimeEffectModel : EffectModel
    {
        public GoodModel[] possibleGoods; public int amount; public float interval;
        private static Services.GameServices ServicesNow => Controller.GameController.Instance.GameServices;
        public override void OnApply(EffectContextType type, string model, int id) =>
            ServicesNow.StateService.Effects.goodsToRemove.Add(new() { model = Name, contextId = id, nextTick = ServicesNow.GameTimeService.Time + interval });
        public override void OnRemove(EffectContextType type, string model, int id) =>
            ServicesNow.StateService.Effects.goodsToRemove.RemoveAll(r => r.model == Name);
    }
}
