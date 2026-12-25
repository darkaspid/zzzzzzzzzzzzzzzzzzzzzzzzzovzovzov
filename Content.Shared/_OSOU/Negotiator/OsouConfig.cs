#define OSOU_BLOODSTREAM
#define OSOU_PULLER
#define OSOU_HELD_SPEED
#define OSOU_CLOTHSPEED
#define OSOU_LISTEN
#define OSOU_RADIO_CHANNELS
#define OSOU_RADIO_RECEIVE
#define OSOU_RADIO_JAM
#define OSOU_PAPER_CONTENT
#define OSOU_SUITSENSOR
#define OSOU_CABLE
#define OSOU_FLASH
#define OSOU_FOOTSTEP_EVENT
#define OSOU_DOOR
#define OSOU_WELD
#define OSOU_SILENT_STEPS
#define OSOU_EXPLOSIVE
#define OSOU_KEYS
namespace Content.Shared._OSOU.Negotiator;

/// <summary>Сгенерировано Install-OsouNegotiator.ps1 по результатам индексации репозитория.</summary>
public static class OsouConfig
{
    public const string OutfitSuit = "OsouClothingSuit";
    public const string OutfitUniform = "OsouClothingUniform";
    public const string OutfitHeadset = "OsouClothingHeadset";
    public const string OutfitVisor = "OsouClothingVisor";
    public const string OutfitBoots = "OsouClothingBoots";
    public const string ItemMegaphone = "OsouMegaphone";
    public const string ItemFlag = "OsouWhiteFlag";
    public const string ItemNotebook = "OsouNotebook";
    public const string ItemBeacon = "OsouBeacon";
    public const string SndShieldHit = "/Audio/Effects/sparks3.ogg";
    public const string SndShieldBreak = "/Audio/Effects/Lightning/lightningshock.ogg";
    public const string SndShieldUp = "/Audio/Machines/twobeep.ogg";
    public const string SndCloak = "/Audio/Magic/blink.ogg";
    public const string SndHeal = "/Audio/Items/hypospray.ogg";
    public const string SndLowCharge = "/Audio/Machines/warning_buzzer.ogg";
    public const string ExternalRadioChannel = "Syndicate";
    public const string SilencePath = "/Audio/Weapons/Guns/Gunshots/silenced.ogg";
    public static readonly string[] IssueWeaponProtoIds = {  };
    public static readonly string[] VisorSlots = { "eyes", "head" };
    public static readonly string[] ShuttleNameHints = { "ОСОУ", "OSOU", "ERT", "Emergency Response", "Центком", "CentCom" };
    public static readonly string[] NightVisionComps = { "NightVision" };
    public static readonly string[] ThermalVisionComps = { "ThermalVision" };
}