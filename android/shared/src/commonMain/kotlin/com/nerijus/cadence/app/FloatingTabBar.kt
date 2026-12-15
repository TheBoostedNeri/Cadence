package com.nerijus.cadence.app

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import com.nerijus.cadence.designsystem.Elevation
import com.nerijus.cadence.designsystem.Layout
import com.nerijus.cadence.designsystem.Motion
import com.nerijus.cadence.designsystem.Opacity
import com.nerijus.cadence.designsystem.Spacing

/**
 * The tabs, like the iPhone app's iOS 26 tab bar: a floating capsule holding Home, Discover,
 * Playlists and Recents, with Search as its own circle beside it. The chosen tab sits on a soft
 * pill that glides between tabs, tinted with the app color; tabs shrink a little while pressed,
 * with no Android ripple.
 */
@Composable
fun FloatingTabBar(selected: AppTab, onSelect: (AppTab) -> Unit, modifier: Modifier = Modifier) {
    val mainTabs = AppTab.entries.filter { it != AppTab.Search }
    Row(
        modifier.fillMaxWidth().padding(horizontal = Spacing.large),
        horizontalArrangement = Arrangement.spacedBy(Spacing.small),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        BoxWithConstraints(
            Modifier
                .weight(1f)
                .height(Layout.tabBarHeight)
                .glassCapsule(),
        ) {
            val inset = Layout.tabBarPillInset
            val itemWidth = (maxWidth - inset * 2) / mainTabs.size
            val index = mainTabs.indexOf(selected)
            // Glides to the chosen tab on the app's spring, and fades while Search is chosen.
            val pillOffset by animateDpAsState(itemWidth * index.coerceAtLeast(0), Motion.standard(), label = "pill")
            val pillAlpha by animateFloatAsState(if (index >= 0) 1f else 0f, Motion.smooth(), label = "pillAlpha")
            Box(
                Modifier
                    .padding(inset)
                    .offset(x = pillOffset)
                    .width(itemWidth)
                    .fillMaxHeight()
                    .graphicsLayer { alpha = pillAlpha }
                    .background(pillColor(), CircleShape),
            )
            Row(Modifier.fillMaxSize().padding(inset)) {
                mainTabs.forEach { tab ->
                    TabItem(tab, tab == selected, Modifier.weight(1f).fillMaxHeight()) { onSelect(tab) }
                }
            }
        }
        // Search on its own, as iOS 26 places a search tab.
        Box(
            Modifier
                .size(Layout.tabBarHeight)
                .glassCapsule(),
        ) {
            val isSearch = selected == AppTab.Search
            val searchPillAlpha by animateFloatAsState(if (isSearch) 1f else 0f, Motion.smooth(), label = "searchPill")
            Box(
                Modifier
                    .fillMaxSize()
                    .padding(Layout.tabBarPillInset)
                    .graphicsLayer { alpha = searchPillAlpha }
                    .background(pillColor(), CircleShape),
            )
            TabItem(AppTab.Search, isSearch, Modifier.fillMaxSize().padding(Layout.tabBarPillInset), showsLabel = false) {
                onSelect(AppTab.Search)
            }
        }
    }
}

@Composable
private fun TabItem(
    tab: AppTab,
    isSelected: Boolean,
    modifier: Modifier,
    showsLabel: Boolean = true,
    onClick: () -> Unit,
) {
    val interaction = remember { MutableInteractionSource() }
    val isPressed by interaction.collectIsPressedAsState()
    val scale by animateFloatAsState(if (isPressed) Layout.pressedTabScale else 1f, Motion.standard(), label = "press")
    val tint by animateColorAsState(
        if (isSelected) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurface,
        Motion.smooth(),
        label = "tint",
    )
    // The whole slot takes taps, corners included; there's no ripple to clip.
    Column(
        modifier
            .selectable(
                selected = isSelected,
                interactionSource = interaction,
                indication = null,
                role = Role.Tab,
                onClick = onClick,
            )
            .graphicsLayer {
                scaleX = scale
                scaleY = scale
            },
        verticalArrangement = Arrangement.Center,
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Icon(
            tab.icon,
            contentDescription = if (showsLabel) null else tab.title,
            tint = tint,
            modifier = Modifier.size(Layout.tabIconSide),
        )
        if (showsLabel) {
            Text(
                tab.title,
                style = MaterialTheme.typography.labelSmall.copy(fontWeight = FontWeight.Medium),
                color = tint,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

/** Behind the chosen tab: a faint wash of the text color, like iOS 26's selection. */
@Composable
private fun pillColor(): Color = MaterialTheme.colorScheme.onSurface.copy(alpha = Opacity.tabPill)

/** A floating capsule standing in for iOS 26's Liquid Glass: the page behind it blurred, under a
 *  wash of the page's surface and a faint edge. Without a backdrop to blur (before Android 12, or
 *  beside the rail), the surface is nearly opaque with a soft shadow instead. */
@Composable
fun Modifier.glassCapsule(): Modifier {
    val backdrop = LocalBarBackdrop.current
    val surface = MaterialTheme.colorScheme.surface
    val edge = Modifier.border(Layout.hairline, MaterialTheme.colorScheme.onSurface.copy(alpha = Opacity.glassBorder), CircleShape)
    return if (backdrop != null) {
        // No elevation shadow: it would show through the glass as a gray smudge.
        this
            .barBackdrop(backdrop, CircleShape)
            .background(surface.copy(alpha = Opacity.glassOverBlur), CircleShape)
            .then(edge)
    } else {
        this
            .shadow(Elevation.floatingBar, CircleShape, clip = false, ambientColor = Color.Black.copy(alpha = Opacity.floatingShadow), spotColor = Color.Black.copy(alpha = Opacity.floatingShadow))
            .background(surface.copy(alpha = Opacity.glassBar), CircleShape)
            .then(edge)
    }
}
