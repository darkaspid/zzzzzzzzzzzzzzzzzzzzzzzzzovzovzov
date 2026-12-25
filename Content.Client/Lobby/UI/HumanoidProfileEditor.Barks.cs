// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Goobstation.Common.Barks;
using Content.Goobstation.Shared.TTS;
using Content.Goobstation.Common.TTS;
using System.Linq;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private List<BarkPrototype> _barkPrototypes = new();
    private List<TTSVoicePrototype> _ttsVoicePrototypes = new();

    private void InitializeBarkVoice()
    {

        BarkVoiceButton.OnItemSelected += args =>
        {
            BarkVoiceButton.SelectId(args.Id);
            SetBarkVoice(_barkPrototypes[args.Id]);
            PlayPreviewBark();
        };

        BarkVoiceButton.OnPlayPressed += id => PlayPreviewBark(_barkPrototypes[id]);
    }

    private void InitializeTTSVoice()
    {
        TTSVoiceButton.OnItemSelected += args =>
        {
            TTSVoiceButton.SelectId(args.Id);
            SetTTSVoice(_ttsVoicePrototypes[args.Id]);
        };

        TTSVoiceButton.OnPlayPressed += id =>
        {
            var voice = _ttsVoicePrototypes[id];
            var ev = new PreviewTTSEvent(voice.ID);
            _entManager.EventBus.RaiseEvent(EventSource.Local, ref ev);
        };
    }

    private void UpdateTTSVoice()
    {
        if (Profile is null)
            return;

        _ttsVoicePrototypes = _prototypeManager
            .EnumeratePrototypes<TTSVoicePrototype>()
            .OrderBy(o => Loc.GetString(o.Name))
            .ToList();

        TTSVoiceButton.Clear();

        var selectedId = -1;
        for (var i = 0; i < _ttsVoicePrototypes.Count; i++)
        {
            var voice = _ttsVoicePrototypes[i];
            if (voice.ID == Profile.TTSVoice)
                selectedId = i;

            TTSVoiceButton.AddItem(Loc.GetString(voice.Name), i);
        }

        if (selectedId == -1)
            selectedId = 0;

        TTSVoiceButton.SelectId(selectedId);
        SetTTSVoice(_ttsVoicePrototypes[selectedId]);
    }

    private void UpdateBarkVoice()
    {
        if (Profile is null)
            return;

        _barkPrototypes = _prototypeManager
            .EnumeratePrototypes<BarkPrototype>()
            .Where(o => o.RoundStart &&
                        (o.SpeciesWhitelist is null ||
                         o.SpeciesWhitelist.Contains(Profile.Species)))
            .OrderBy(o => Loc.GetString(o.ID))
            .ToList();

        BarkVoiceButton.Clear();

        var selectedBarkId = -1;
        for (var i = 0; i < _barkPrototypes.Count; i++)
        {
            var bark = _barkPrototypes[i];
            if (bark == Profile.BarkVoice)
                selectedBarkId = i;

            BarkVoiceButton.AddItem(Loc.GetString(bark.Name), i);
        }

        if (selectedBarkId == -1)
            selectedBarkId = 0;

        BarkVoiceButton.SelectId(selectedBarkId);
        SetBarkVoice(_barkPrototypes[selectedBarkId]);
    }

    private void PlayPreviewBark(BarkPrototype? bark = null)
    {
        if (Profile is null)
            return;
        var ev = new PreviewBarkEvent(bark?.ID ?? Profile.BarkVoice.Id);
        _entManager.EventBus.RaiseEvent(EventSource.Local, ref ev);
    }
}
