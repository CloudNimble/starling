// SPDX-License-Identifier: Apache-2.0
mod engine;
mod ffi;

use std::sync::Arc;
use std::sync::mpsc::Sender;

use futures::StreamExt;
use gpui::{
    App, Application, Bounds, Context, FocusHandle, KeyDownEvent, MouseButton, MouseDownEvent,
    MouseMoveEvent, MouseUpEvent, ObjectFit, Pixels, Point, RenderImage, ScrollWheelEvent, Size,
    Window, WindowBounds, WindowOptions, div, img, prelude::*, px, size, white,
};
use image::{Frame, RgbaImage};
use smallvec::SmallVec;

use engine::Command;
use ffi::{Button, Modifiers};

struct Page {
    commands: Sender<Command>,
    frame: Option<Arc<RenderImage>>,
    viewport: Size<u32>,
    /// Device pixels per logical pixel, as last sent to the engine.
    scale: f32,
    focus: FocusHandle,
}

impl Page {
    fn new(url: String, window: &mut Window, cx: &mut Context<Self>) -> Self {
        let viewport = css_viewport(window);
        let scale = window.scale_factor();
        let (commands, mut frames) =
            engine::spawn(url, viewport.width, viewport.height, f64::from(scale));
        cx.spawn_in(window, async move |page, cx| {
            while let Some(frame) = frames.next().await {
                let Some(image) = to_render_image(frame) else {
                    continue;
                };
                let updated = page.update_in(cx, |page, window, cx| {
                    // gpui keeps each image's texture in the sprite atlas until told to drop it.
                    if let Some(old) = page.frame.replace(image) {
                        cx.drop_image(old, Some(window));
                    }
                    cx.notify();
                });
                if updated.is_err() {
                    break;
                }
            }
        })
        .detach();
        cx.observe_window_bounds(window, Self::window_changed).detach();

        let focus = cx.focus_handle();
        focus.focus(window);
        Self {
            commands,
            frame: None,
            viewport,
            scale,
            focus,
        }
    }

    fn send(&self, command: Command) {
        _ = self.commands.send(command);
    }

    fn window_changed(&mut self, window: &mut Window, _: &mut Context<Self>) {
        let viewport = css_viewport(window);
        if viewport != self.viewport {
            self.viewport = viewport;
            self.send(Command::Resize {
                width: viewport.width,
                height: viewport.height,
            });
        }
        let scale = window.scale_factor();
        if scale != self.scale {
            self.scale = scale;
            self.send(Command::DeviceScale(f64::from(scale)));
        }
    }

    fn pointer_down(&mut self, event: &MouseDownEvent, _: &mut Window, _: &mut Context<Self>) {
        let Some(button) = button(event.button) else {
            return;
        };
        let (x, y) = css_point(event.position);
        self.send(Command::PointerDown {
            x,
            y,
            button,
            modifiers: modifiers(event.modifiers),
        });
    }

    fn pointer_up(&mut self, event: &MouseUpEvent, _: &mut Window, _: &mut Context<Self>) {
        let Some(button) = button(event.button) else {
            return;
        };
        let (x, y) = css_point(event.position);
        self.send(Command::PointerUp {
            x,
            y,
            button,
            modifiers: modifiers(event.modifiers),
        });
    }

    fn pointer_move(&mut self, event: &MouseMoveEvent, _: &mut Window, _: &mut Context<Self>) {
        let (x, y) = css_point(event.position);
        self.send(Command::PointerMove { x, y });
    }

    fn scroll(&mut self, event: &ScrollWheelEvent, window: &mut Window, _: &mut Context<Self>) {
        let (x, y) = css_point(event.position);
        let delta = event.delta.pixel_delta(window.line_height());
        // gpui reports how far the content moves. Starling takes how far the scroll offset moves.
        self.send(Command::Scroll {
            x,
            y,
            delta_x: -f64::from(f32::from(delta.x)),
            delta_y: -f64::from(f32::from(delta.y)),
        });
    }

    fn key_down(&mut self, event: &KeyDownEvent, _: &mut Window, _: &mut Context<Self>) {
        let keystroke = &event.keystroke;
        let held = keystroke.modifiers;
        let key = if let Some(key) = dom_key(&keystroke.key) {
            key
        } else if let Some(text) = keystroke
            .key_char
            .as_deref()
            .filter(|_| !held.control && !held.platform)
        {
            // A key press inserts only one character, and not while Alt is held.
            if held.alt || text.chars().count() != 1 {
                self.send(Command::TypeText(text.to_owned()));
                return;
            }
            text
        } else if keystroke.key.chars().count() == 1 {
            &keystroke.key
        } else {
            return;
        };
        self.send(Command::PressKey {
            key: key.to_owned(),
            modifiers: modifiers(held),
        });
    }
}

impl Render for Page {
    fn render(&mut self, window: &mut Window, cx: &mut Context<Self>) -> impl IntoElement {
        let scale = window.scale_factor();
        let mut root = div()
            .size_full()
            .bg(white())
            .track_focus(&self.focus)
            .on_mouse_move(cx.listener(Self::pointer_move))
            .on_scroll_wheel(cx.listener(Self::scroll))
            .on_key_down(cx.listener(Self::key_down));
        for button in [MouseButton::Left, MouseButton::Right, MouseButton::Middle] {
            root = root
                .on_mouse_down(button, cx.listener(Self::pointer_down))
                .on_mouse_up(button, cx.listener(Self::pointer_up))
                // A release outside the window must still end the press in the engine.
                .on_mouse_up_out(button, cx.listener(Self::pointer_up));
        }
        root.children(self.frame.clone().map(|frame| {
            // The box is the frame's size in logical pixels, so each texel covers one device pixel.
            let texels = frame.size(0);
            img(frame)
                .flex_none()
                .w(px(texels.width.0 as f32 / scale))
                .h(px(texels.height.0 as f32 / scale))
                .object_fit(ObjectFit::Fill)
        }))
    }
}

/// The page fills the window, so one gpui logical pixel is one CSS pixel at any device scale.
fn css_viewport(window: &Window) -> Size<u32> {
    let viewport = window.viewport_size();
    size(
        f32::from(viewport.width).round().max(1.0) as u32,
        f32::from(viewport.height).round().max(1.0) as u32,
    )
}

fn css_point(position: Point<Pixels>) -> (f64, f64) {
    (
        f64::from(f32::from(position.x)),
        f64::from(f32::from(position.y)),
    )
}

fn button(button: MouseButton) -> Option<Button> {
    match button {
        MouseButton::Left => Some(Button::Primary),
        MouseButton::Middle => Some(Button::Middle),
        MouseButton::Right => Some(Button::Secondary),
        MouseButton::Navigate(_) => None,
    }
}

fn modifiers(held: gpui::Modifiers) -> Modifiers {
    Modifiers {
        shift: held.shift,
        control: held.control,
        alt: held.alt,
        meta: held.platform,
    }
}

/// Maps a gpui key name to a DOM key name for keys that do not type text.
fn dom_key(key: &str) -> Option<&'static str> {
    Some(match key {
        "enter" => "Enter",
        "backspace" => "Backspace",
        "tab" => "Tab",
        "left" => "ArrowLeft",
        "right" => "ArrowRight",
        "up" => "ArrowUp",
        "down" => "ArrowDown",
        _ => return None,
    })
}

/// gpui samples `RenderImage` bytes as straight-alpha BGRA, despite the `RgbaImage` container.
fn to_render_image(frame: engine::Frame) -> Option<Arc<RenderImage>> {
    let buffer = RgbaImage::from_raw(frame.width, frame.height, frame.bgra)?;
    Some(Arc::new(RenderImage::new(SmallVec::from_elem(
        Frame::new(buffer),
        1,
    ))))
}

fn main() {
    let url = std::env::args()
        .nth(1)
        .unwrap_or_else(|| "https://example.com/".to_owned());

    Application::new().run(move |cx: &mut App| {
        cx.on_window_closed(|cx| {
            if cx.windows().is_empty() {
                cx.quit();
            }
        })
        .detach();

        let bounds = Bounds::centered(None, size(px(1024.0), px(768.0)), cx);
        cx.open_window(
            WindowOptions {
                window_bounds: Some(WindowBounds::Windowed(bounds)),
                ..Default::default()
            },
            |window, cx| cx.new(|cx| Page::new(url, window, cx)),
        )
        .expect("open the window");
        cx.activate(true);
    });
}
