#ifndef INPUT_CORE_2D_DEPRECATED_INCLUDED
#define INPUT_CORE_2D_DEPRECATED_INCLUDED

// Deprecated 2D sprite shader API, kept so custom sprite shaders that still use it continue to compile.

// Deprecated: no longer needs to be called. Sprite flip is read directly from unity_SpriteProps.
void SetUpSpriteInstanceProperties()
{
}

#endif // INPUT_CORE_2D_DEPRECATED_INCLUDED
