// SPDX-License-Identifier: Apache-2.0
//! Runs the Starling session on its own thread, because every call blocks.

use std::sync::mpsc::{Receiver, RecvTimeoutError, Sender, channel};
use std::thread;
use std::time::Duration;

use futures::channel::mpsc::{UnboundedReceiver, UnboundedSender, unbounded};

use crate::ffi::{Button, Error, ErrorCode, Modifiers, Session};

/// How long the thread waits for input before it advances page time.
const ADVANCE_INTERVAL: Duration = Duration::from_millis(50);

/// Positions and sizes are in CSS pixels of the viewport.
pub enum Command {
    PointerDown { x: f64, y: f64, button: Button, modifiers: Modifiers },
    PointerUp { x: f64, y: f64, button: Button, modifiers: Modifiers },
    PointerMove { x: f64, y: f64 },
    /// A positive `delta_y` scrolls toward the end of the page.
    Scroll { x: f64, y: f64, delta_x: f64, delta_y: f64 },
    Resize { width: u32, height: u32 },
    /// Device pixels per CSS pixel.
    DeviceScale(f64),
    /// Each character fires `keydown` and `keyup` with no modifiers.
    TypeText(String),
    /// `key` is a DOM key name such as `Enter` or `a`.
    PressKey { key: String, modifiers: Modifiers },
}

pub struct Frame {
    /// In device pixels, as is `height`.
    pub width: u32,
    pub height: u32,
    /// Top-down, straight alpha, `width * 4` bytes per row.
    pub bgra: Vec<u8>,
}

/// Loads `url` and sends a frame each time the engine reports a stale one.
/// The thread destroys the session when the returned `Sender` is dropped.
/// `width` and `height` are CSS pixels. `scale` is device pixels per CSS pixel.
pub fn spawn(
    url: String,
    width: u32,
    height: u32,
    scale: f64,
) -> (Sender<Command>, UnboundedReceiver<Frame>) {
    let (command_tx, command_rx) = channel();
    let (frame_tx, frame_rx) = unbounded();
    thread::Builder::new()
        .name("starling".to_owned())
        .spawn(move || {
            if let Err(error) = run(&url, width, height, scale, command_rx, frame_tx) {
                eprintln!("starling: {error}");
            }
        })
        .expect("spawn the engine thread");
    (command_tx, frame_rx)
}

fn run(
    url: &str,
    width: u32,
    height: u32,
    scale: f64,
    commands: Receiver<Command>,
    frames: UnboundedSender<Frame>,
) -> Result<(), Error> {
    let mut session = Session::new(width, height)?;
    session.set_device_scale(scale)?;
    session.navigate(url)?;

    loop {
        if session.needs_render()? {
            let rgba = session.render()?;
            let mut bgra = rgba.pixels;
            for pixel in bgra.chunks_exact_mut(4) {
                pixel.swap(0, 2);
            }
            let frame = Frame {
                width: rgba.width,
                height: rgba.height,
                bgra,
            };
            if frames.unbounded_send(frame).is_err() {
                return Ok(());
            }
        }

        let batch = match commands.recv_timeout(ADVANCE_INTERVAL) {
            Ok(first) => {
                let mut batch = vec![first];
                for command in commands.try_iter() {
                    merge(&mut batch, command);
                }
                batch
            }
            Err(RecvTimeoutError::Timeout) => Vec::new(),
            Err(RecvTimeoutError::Disconnected) => return Ok(()),
        };
        for command in batch {
            report(apply(&mut session, command));
        }
        report(session.advance());
    }
}

/// Appends `command`, folding it into the last one when only the newest value matters.
/// Input arrives faster than the engine paints, so this keeps the queue from growing.
fn merge(batch: &mut Vec<Command>, command: Command) {
    match (batch.last_mut(), command) {
        (Some(Command::PointerMove { x, y }), Command::PointerMove { x: new_x, y: new_y }) => {
            (*x, *y) = (new_x, new_y);
        }
        (Some(Command::Resize { width, height }), Command::Resize { width: w, height: h }) => {
            (*width, *height) = (w, h);
        }
        (Some(Command::DeviceScale(scale)), Command::DeviceScale(new_scale)) => {
            *scale = new_scale;
        }
        (
            Some(Command::Scroll { x, y, delta_x, delta_y }),
            Command::Scroll { x: new_x, y: new_y, delta_x: dx, delta_y: dy },
        ) => {
            (*x, *y) = (new_x, new_y);
            *delta_x += dx;
            *delta_y += dy;
        }
        (_, command) => batch.push(command),
    }
}

fn apply(session: &mut Session, command: Command) -> Result<(), Error> {
    match command {
        Command::PointerDown { x, y, button, modifiers } => {
            session.pointer_down(x, y, button, modifiers)
        }
        Command::PointerUp { x, y, button, modifiers } => {
            session.pointer_up(x, y, button, modifiers)
        }
        Command::PointerMove { x, y } => session.pointer_move(x, y),
        Command::Scroll { x, y, delta_x, delta_y } => session.scroll(x, y, delta_x, delta_y),
        Command::Resize { width, height } => session.resize(width, height),
        Command::DeviceScale(scale) => session.set_device_scale(scale),
        // Typing while no text control has focus is ordinary use, not a fault.
        Command::TypeText(text) => match session.type_text(&text) {
            Err(Error::Session { code: ErrorCode::NoTextFocus, .. }) => Ok(()),
            result => result,
        },
        Command::PressKey { key, modifiers } => session.press_key(&key, modifiers),
    }
}

fn report(result: Result<(), Error>) {
    if let Err(error) = result {
        eprintln!("starling: {error}");
    }
}
