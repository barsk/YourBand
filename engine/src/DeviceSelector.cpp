#include "DeviceSelector.h"

#include <algorithm>
#include <vector>

namespace gt
{

namespace
{
    // three rows of JUCE's channel list: 22 px each, 2 px between them and a 1 px outline (two rows are too low for JUCE
    // to draw the scrollbar, and nothing would show that there are more)
    constexpr int listHeight = 3 * 22 + 2 * 2 + 2;

    /** A list of channels: the only thing in the settings panel that scrolls. */
    bool scrolls (const juce::Component& c)
    {
        for (auto* child : c.getChildren())
            if (dynamic_cast<juce::Viewport*> (child) != nullptr || scrolls (*child))
                return true;
        return false;
    }
}

DeviceSelector::DeviceSelector (juce::AudioDeviceManager& devices)
    : juce::AudioDeviceSelectorComponent (devices, 1, 2, 2, 2, false, false, false, false)
{
    resized();  // (JUCE's constructor has laid it out, but as its own class)
}

void DeviceSelector::resized()
{
    if (layingOut)  // (the layout below changes sizes, this one's too)
        return;
    const juce::ScopedValueSetter<bool> setter (layingOut, true);
    juce::AudioDeviceSelectorComponent::resized();

    // its children: the device type's dropdown and label, and the settings panel
    for (auto* child : getChildren())
        if (dynamic_cast<juce::ComboBox*> (child) == nullptr && dynamic_cast<juce::Label*> (child) == nullptr)
        {
            // (the panel itself keeps its size: a new one would make it lay its lists out in full again. When it does that
            // by itself, for a change of the device, its height changes, and childBoundsChanged brings us back here)
            setSize (getWidth(), child->getY() + shortenLists (*child) + getItemHeight() / 4);
        }
}

void DeviceSelector::childBoundsChanged (juce::Component* child)
{
    if (! layingOut)
        juce::AudioDeviceSelectorComponent::childBoundsChanged (child);
}

int DeviceSelector::shortenLists (juce::Component& panel) const
{
    std::vector<juce::Component*> items;  // from the top; a label follows what it is attached to
    for (auto* c : panel.getChildren())
        if (auto* label = dynamic_cast<juce::Label*> (c); label == nullptr || label->getAttachedComponent() == nullptr)
            items.push_back (c);
    std::stable_sort (items.begin(), items.end(), [] (auto* a, auto* b) { return a->getY() < b->getY(); });

    int saved = 0, bottom = 0;
    for (auto* c : items)
    {
        const auto y = c->getY() - saved;
        if (! scrolls (*c))
        {
            c->setTopLeftPosition (c->getX(), y);
            bottom = juce::jmax (bottom, c->getBottom());
            continue;
        }
        const auto height = juce::jmin (c->getHeight(), listHeight);
        saved += c->getHeight() - height;
        c->setBounds (c->getX(), y, c->getWidth(), height);
        bottom = juce::jmax (bottom, c->getBottom());
        for (auto* other : panel.getChildren())  // its label: beside its first row, not its middle
            if (auto* label = dynamic_cast<juce::Label*> (other); label != nullptr && label->getAttachedComponent() == c)
                label->setBounds (0, y, c->getX(), getItemHeight());
    }
    return bottom;
}

} // namespace gt
