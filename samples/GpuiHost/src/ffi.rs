// SPDX-License-Identifier: Apache-2.0
//! Safe wrapper over `src/Starling.Native/starling.h`.

use std::ffi::{CStr, CString, c_char};
use std::fmt;
use std::ptr::NonNull;

#[repr(C)]
struct RawSession {
    _opaque: [u8; 0],
}

unsafe extern "C" {
    fn starling_session_create(width: i32, height: i32) -> *mut RawSession;
    fn starling_session_destroy(session: *mut RawSession);
    fn starling_navigate(session: *mut RawSession, url: *const c_char) -> i32;
    fn starling_advance(session: *mut RawSession) -> i32;
    fn starling_resize(session: *mut RawSession, width: i32, height: i32) -> i32;
    fn starling_scroll(session: *mut RawSession, x: f64, y: f64, delta_x: f64, delta_y: f64)
    -> i32;
    fn starling_pointer_move(session: *mut RawSession, x: f64, y: f64) -> i32;
    fn starling_pointer_down(
        session: *mut RawSession,
        x: f64,
        y: f64,
        button: i32,
        modifiers: u32,
    ) -> i32;
    fn starling_pointer_up(
        session: *mut RawSession,
        x: f64,
        y: f64,
        button: i32,
        modifiers: u32,
    ) -> i32;
    fn starling_type_text(session: *mut RawSession, text: *const c_char) -> i32;
    fn starling_press_key_with_modifiers(
        session: *mut RawSession,
        key: *const c_char,
        modifiers: u32,
    ) -> i32;
    fn starling_set_device_scale(session: *mut RawSession, scale: f64) -> i32;
    fn starling_frame_size(session: *mut RawSession, width: *mut i32, height: *mut i32) -> i32;
    fn starling_needs_render(session: *mut RawSession) -> i32;
    fn starling_render(
        session: *mut RawSession,
        buffer: *mut u8,
        capacity: usize,
        width: *mut i32,
        height: *mut i32,
    ) -> i32;
    fn starling_last_error() -> *const c_char;
    fn starling_session_error_code(session: *mut RawSession) -> i32;
    fn starling_session_error(
        session: *mut RawSession,
        buffer: *mut c_char,
        capacity: usize,
        length: *mut usize,
    ) -> i32;
}

/// The `STARLING_ERROR_*` code of a failed session call.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ErrorCode {
    /// Also stands for a code this wrapper does not know.
    Other,
    Stopped,
    NoPage,
    NoTextFocus,
    BufferTooSmall,
}

impl ErrorCode {
    fn from_raw(code: i32) -> Self {
        match code {
            2 => Self::Stopped,
            3 => Self::NoPage,
            4 => Self::NoTextFocus,
            5 => Self::BufferTooSmall,
            _ => Self::Other,
        }
    }
}

#[derive(Debug)]
pub enum Error {
    /// The engine could not create a session.
    Create(String),
    /// Text for the engine held a NUL byte, so no call was made.
    InteriorNul,
    Session { code: ErrorCode, message: String },
}

impl fmt::Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        match self {
            Self::Create(message) => write!(f, "{message}"),
            Self::InteriorNul => write!(f, "text holds a NUL byte"),
            Self::Session { code, message } => write!(f, "{message} ({code:?})"),
        }
    }
}

/// Modifier keys held during a key press or pointer button call.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Modifiers {
    pub shift: bool,
    pub control: bool,
    pub alt: bool,
    pub meta: bool,
}

impl Modifiers {
    fn bits(self) -> u32 {
        u32::from(self.shift)
            | u32::from(self.control) << 1
            | u32::from(self.alt) << 2
            | u32::from(self.meta) << 3
    }
}

/// Numbered as `STARLING_BUTTON_*`.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Button {
    Primary = 0,
    Middle = 1,
    Secondary = 2,
}

/// One live page. `NonNull` keeps this type `!Send`, so every call happens on the thread
/// that created the session.
pub struct Session(NonNull<RawSession>);

pub struct Rgba {
    /// In device pixels, as is `height`.
    pub width: u32,
    pub height: u32,
    /// Top-down, straight alpha, `width * 4` bytes per row.
    pub pixels: Vec<u8>,
}

impl Session {
    /// The viewport is in CSS pixels.
    pub fn new(width: u32, height: u32) -> Result<Self, Error> {
        let raw = unsafe { starling_session_create(width as i32, height as i32) };
        NonNull::new(raw)
            .map(Self)
            .ok_or_else(|| Error::Create(last_error()))
    }

    pub fn navigate(&mut self, url: &str) -> Result<(), Error> {
        let url = c_string(url)?;
        self.check(unsafe { starling_navigate(self.0.as_ptr(), url.as_ptr()) })
    }

    /// Runs due timers, scroll events and animation frames.
    pub fn advance(&mut self) -> Result<(), Error> {
        self.check(unsafe { starling_advance(self.0.as_ptr()) })
    }

    /// The viewport is in CSS pixels.
    pub fn resize(&mut self, width: u32, height: u32) -> Result<(), Error> {
        self.check(unsafe { starling_resize(self.0.as_ptr(), width as i32, height as i32) })
    }

    /// `scale` is device pixels per CSS pixel.
    pub fn set_device_scale(&mut self, scale: f64) -> Result<(), Error> {
        self.check(unsafe { starling_set_device_scale(self.0.as_ptr(), scale) })
    }

    /// A positive `delta_y` scrolls toward the end of the page.
    pub fn scroll(&mut self, x: f64, y: f64, delta_x: f64, delta_y: f64) -> Result<(), Error> {
        self.check(unsafe { starling_scroll(self.0.as_ptr(), x, y, delta_x, delta_y) })
    }

    pub fn pointer_move(&mut self, x: f64, y: f64) -> Result<(), Error> {
        self.check(unsafe { starling_pointer_move(self.0.as_ptr(), x, y) })
    }

    /// The button stays held until `pointer_up` for the same button.
    pub fn pointer_down(
        &mut self,
        x: f64,
        y: f64,
        button: Button,
        modifiers: Modifiers,
    ) -> Result<(), Error> {
        self.check(unsafe {
            starling_pointer_down(self.0.as_ptr(), x, y, button as i32, modifiers.bits())
        })
    }

    /// A primary release on the element that took the press also clicks it.
    pub fn pointer_up(
        &mut self,
        x: f64,
        y: f64,
        button: Button,
        modifiers: Modifiers,
    ) -> Result<(), Error> {
        self.check(unsafe {
            starling_pointer_up(self.0.as_ptr(), x, y, button as i32, modifiers.bits())
        })
    }

    /// Fires `keydown`, inserts, then fires `keyup` for each character. Fails with
    /// `ErrorCode::NoTextFocus` when a character found no focused text control, after every
    /// key event has fired.
    pub fn type_text(&mut self, text: &str) -> Result<(), Error> {
        let text = c_string(text)?;
        self.check(unsafe { starling_type_text(self.0.as_ptr(), text.as_ptr()) })
    }

    /// `key` is a DOM key name such as `Enter` or `a`. A one-character key also inserts into
    /// a focused text control, unless Control, Alt or Meta is held.
    pub fn press_key(&mut self, key: &str, modifiers: Modifiers) -> Result<(), Error> {
        let key = c_string(key)?;
        self.check(unsafe {
            starling_press_key_with_modifiers(self.0.as_ptr(), key.as_ptr(), modifiers.bits())
        })
    }

    /// False when `render` would return the same pixels as its last frame.
    pub fn needs_render(&mut self) -> Result<bool, Error> {
        match unsafe { starling_needs_render(self.0.as_ptr()) } {
            0 => Ok(false),
            1 => Ok(true),
            _ => Err(self.error()),
        }
    }

    pub fn render(&mut self) -> Result<Rgba, Error> {
        let (mut width, mut height) = (0i32, 0i32);
        self.check(unsafe { starling_frame_size(self.0.as_ptr(), &mut width, &mut height) })?;
        let mut pixels = vec![0; width as usize * height as usize * 4];
        self.check(unsafe {
            starling_render(
                self.0.as_ptr(),
                pixels.as_mut_ptr(),
                pixels.len(),
                &mut width,
                &mut height,
            )
        })?;
        Ok(Rgba {
            width: width as u32,
            height: height as u32,
            pixels,
        })
    }

    fn check(&self, status: i32) -> Result<(), Error> {
        if status == 0 {
            Ok(())
        } else {
            Err(self.error())
        }
    }

    /// Reads the failure of the last call on this session that returned -1.
    fn error(&self) -> Error {
        let session = self.0.as_ptr();
        let code = ErrorCode::from_raw(unsafe { starling_session_error_code(session) });
        let mut text = Vec::<u8>::new();
        loop {
            let mut length = 0usize;
            let status = unsafe {
                starling_session_error(session, text.as_mut_ptr().cast(), text.len(), &mut length)
            };
            if status == 0 {
                text.truncate(length);
                break;
            }
            if length < text.len() {
                text.clear();
                break;
            }
            text.resize(length + 1, 0);
        }
        Error::Session {
            code,
            message: String::from_utf8_lossy(&text).into_owned(),
        }
    }
}

impl Drop for Session {
    fn drop(&mut self) {
        unsafe { starling_session_destroy(self.0.as_ptr()) }
    }
}

fn c_string(text: &str) -> Result<CString, Error> {
    CString::new(text).map_err(|_| Error::InteriorNul)
}

/// This thread's last failure. Session calls report through `Session::error` instead.
fn last_error() -> String {
    let text = unsafe { starling_last_error() };
    if text.is_null() {
        return "unknown Starling error".to_owned();
    }
    unsafe { CStr::from_ptr(text) }.to_string_lossy().into_owned()
}
