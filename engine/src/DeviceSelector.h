#pragma once

// The control panel's audio device settings: JUCE's selector, with its lists of channels kept short.

#include <juce_audio_utils/juce_audio_utils.h>

namespace gt
{

/** JUCE's audio device selector lets each list of channels grow to over four rows, so an interface with many inputs and
    outputs makes it taller than the control panel has room for. Here a list shows three rows and scrolls through the
    rest, and what is below it moves up. Its height is what its contents need (it changes with the device): lay out
    what comes after it from getHeight(). */
class DeviceSelector final : public juce::AudioDeviceSelectorComponent
{
public:
    explicit DeviceSelector (juce::AudioDeviceManager&);

    void resized() override;
    void childBoundsChanged (juce::Component*) override;

private:
    /** Shortens the lists in JUCE's settings panel (a private class of its own) and closes the gaps; returns where its
        last control now ends. */
    int shortenLists (juce::Component& panel) const;

    bool layingOut = false;
};

} // namespace gt
