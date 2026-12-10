#ifndef UNIVERSAL_DECLARE_CONTACT_SHADOW_OFFSET_LIMITS_INCLUDED
#define UNIVERSAL_DECLARE_CONTACT_SHADOW_OFFSET_LIMITS_INCLUDED

float _ContactShadowsMaxSmallScaleOffset;
float _ContactShadowsMaxLargeScaleOffset;

float ClampContactShadowSmallScaleOffset(float offset)
{
    return clamp(offset, -_ContactShadowsMaxSmallScaleOffset, _ContactShadowsMaxSmallScaleOffset);
}

float ClampContactShadowLargeScaleOffset(float offset)
{
    return clamp(offset, -_ContactShadowsMaxLargeScaleOffset, _ContactShadowsMaxLargeScaleOffset);
}

#endif
