"use strict";

// 示例 Mod 脚本：完全通过纯 C# DTO / 整型 ID 接口与核心交互，绝不接触任何宿主或 Godot 对象。

mod.registerItemBehavior("swiss_roll_sample:sweet_blessing", {
    canUse: function (ctx) {
        return true;
    },
    use: function (ctx) {
        var heal = (ctx.params && typeof ctx.params.heal === "number") ? ctx.params.heal : 5;
        game.heal(ctx.actorId, heal);
        game.logKey("sample_mod.ate_roll", { amount: heal });
    }
});

mod.registerFacilityBehavior("swiss_roll_sample:display_interact", {
    onInteract: function (ctx) {
        var gift = (ctx.params && ctx.params.gift_item_id) ? ctx.params.gift_item_id : "swiss_roll_sample:swiss_roll_cake";
        game.giveItem(ctx.actorId, gift, 1);
        game.log("sample_mod.got_gift");
    }
});

mod.onBeforeDamage(function (ctx) {
    var hero = game.getHero();
    if (!hero || ctx.targetId !== hero.id) {
        return;
    }
    if (ctx.damageType === "cream_ward_cancel") {
        ctx.cancelled = true;
        return;
    }
    if (ctx.damage > 1) {
        ctx.damage = ctx.damage - 1;
        game.log("sample_mod.ward_blocked");
    }
});
