using Content.Server.Administration.Managers;
using Content.Shared._Goobstation.Ussp;
using Content.Shared.Administration;
using Content.Shared.Database;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._Goobstation.Ussp;

/// <summary>Кнопки в меню "Покарать": дар сталиниума и мобилизация.</summary>
public sealed partial class UsspSmiteSystem : EntitySystem
{
    [Dependency] IAdminManager _admin = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] InventorySystem _inventory = default!;
    [Dependency] SharedPopupSystem _popup = default!;

    private static readonly SoundSpecifier Sound = new SoundPathSpecifier("/Audio/Effects/metal_scrape1.ogg");

    // Порядок важен: сначала комбинезон, остальное поверх.
    private static readonly (string Slot, EntProtoId Item)[] Soldier =
    {
        ("jumpsuit", "ClothingUniformUSSPSoldier"),
        ("outerClothing", "ClothingOuterUSSPCoatSoldier"),
        ("head", "ClothingHeadHelmetUSSP"),
        ("shoes", "ClothingShoesBootsUSSP"),
    };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GetVerbsEvent<Verb>>(OnGetVerbs);
    }

    private void OnGetVerbs(GetVerbsEvent<Verb> args)
    {
        if (!_admin.HasAdminFlag(args.User, AdminFlags.Fun))
            return;

        var target = args.Target;

        if (!HasComp<HumanoidAppearanceComponent>(target))
            return;

        var has = HasComp<StaliniumCreatorComponent>(target);

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString(has ? "ussp-smite-revoke-name" : "ussp-smite-grant-name"),
            Message = Loc.GetString(has ? "ussp-smite-revoke-desc" : "ussp-smite-grant-desc"),
            Category = VerbCategory.Smite,
            Icon = new SpriteSpecifier.Rsi(new ResPath("/Textures/_Goobstation/Ussp/Materials/stalinium.rsi"), "stalinium_3"),
            Impact = LogImpact.Extreme,
            Act = () => Toggle(target),
        });

        if (!HasComp<InventoryComponent>(target))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("ussp-smite-mobilize-name"),
            Message = Loc.GetString("ussp-smite-mobilize-desc"),
            Category = VerbCategory.Smite,
            Icon = new SpriteSpecifier.Rsi(new ResPath("/Textures/_Goobstation/Ussp/Head/helmet.rsi"), "icon"),
            Impact = LogImpact.Extreme,
            Act = () => Mobilize(target),
        });
    }

    private void Toggle(EntityUid target)
    {
        if (RemComp<StaliniumCreatorComponent>(target))
        {
            _popup.PopupEntity(Loc.GetString("ussp-stalinium-lost"), target, target, PopupType.MediumCaution);
            return;
        }

        EnsureComp<StaliniumCreatorComponent>(target);
        _popup.PopupEntity(Loc.GetString("ussp-stalinium-gained"), target, target, PopupType.Large);
        _audio.PlayPvs(Sound, target);
    }

    private void Mobilize(EntityUid target)
    {
        foreach (var (slot, proto) in Soldier)
        {
            // Старая одежда падает на пол, ничего не удаляется.
            _inventory.TryUnequip(target, slot, silent: true, force: true);
            var item = Spawn(proto, Transform(target).Coordinates);
            _inventory.TryEquip(target, item, slot, silent: true, force: true);
        }

        _popup.PopupEntity(Loc.GetString("ussp-mobilized"), target, target, PopupType.Large);
        _audio.PlayPvs(Sound, target);
    }
}
