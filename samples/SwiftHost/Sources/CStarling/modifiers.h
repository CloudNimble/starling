/* SPDX-License-Identifier: Apache-2.0 */
#ifndef CSTARLING_MODIFIERS_H
#define CSTARLING_MODIFIERS_H

#include "../../../../src/Starling.Native/starling.h"

/* Swift does not import a macro that expands through UINT32_C, so these give the flags a type it can read. */
static const uint32_t starling_modifier_shift = STARLING_MODIFIER_SHIFT;
static const uint32_t starling_modifier_control = STARLING_MODIFIER_CONTROL;
static const uint32_t starling_modifier_alt = STARLING_MODIFIER_ALT;
static const uint32_t starling_modifier_meta = STARLING_MODIFIER_META;

#endif
