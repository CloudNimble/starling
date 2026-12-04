// SPDX-License-Identifier: Apache-2.0
//! Safe wrapper over `src/Starling.Native/starling.h`.

use std::ffi::{CStr, CString, c_char};
use std::ptr::NonNull;

#[repr(C)]
struct RawSession {
    _opaque: [u8; 0],
}

unsafe extern "C" {
    fn starling_session_create(width: i32, height: i32) -> *mut RawSession;
    fn starling_session_destroy(session: *mut RawSession);
    fn starling_navigate(session: *mut RawSession, url: *const c_char) -> i32;
    fn starling_click(session: *mut RawSession, x: f64, y: f64) -> i32;
    fn starling_advance(session: *mut RawSession) -> i32;
    fn starling_resize(session: *mut RawSession, width: i32, height: i32) -> i32;
    fn starling_scroll(session: *mut RawSession, x: f64, y: f64, delta_x: f64, delta_y: f64)
    -> i32;
    fn starling_pointer_move(session: *mut RawSession, x: f64, y: f64) -> i32;
    fn starling_type_text(session: *mut RawSession, text: *const c_char) -> i32;
    fn starling_press_key(session: *mut RawSession, key: *const c_char) -> i32;
    fn starling_render(
        session: *mut RawSession,
        buffer: *mut u8,
        capacity: usize,
        width: *mut i32,
        height: *mut i32,
    ) -> i32;
    fn starling_last_error() -> *const c_char;
}

/// One live page. `NonNull` keeps this type `!Send`, so every call and the matching
/// `starling_last_error` read happen on the thread that created the session.
pub struct Session(NonNull<RawSession>);

pub struct Rgba {
    pub width: u32,
    pub height: u32,
    /// Top-down, straight alpha, `width * 4` bytes per row.
    pub pixels: Vec<u8>,
}

impl Session {
    /// The viewport is in CSS pixels.
    pub fn new(width: u32, height: u32) -> Result<Self, String> {
        let raw = unsafe { starling_session_create(width as i32, height as i32) };
        NonNull::new(raw).map(Self).ok_or_else(last_error)
    }

    pub fn navigate(&mut self, url: &str) -> Result<(), String> {
        let url = c_string(url)?;
        check(unsafe { starling_navigate(self.0.as_ptr(), url.as_ptr()) })
    }

    pub fn click(&mut self, x: f64, y: f64) -> Result<(), String> {
        check(unsafe { starling_click(self.0.as_ptr(), x, y) })
    }

    /// Runs due timers, scroll events and animation frames.
    pub fn advance(&mut self) -> Result<(), String> {
        check(unsafe { starling_advance(self.0.as_ptr()) })
    }

    pub fn resize(&mut self, width: u32, height: u32) -> Result<(), String> {
        check(unsafe { starling_resize(self.0.as_ptr(), width as i32, height as i32) })
    }

    /// A positive `delta_y` scrolls toward the end of the page.
    pub fn scroll(&mut self, x: f64, y: f64, delta_x: f64, delta_y: f64) -> Result<(), String> {
        check(unsafe { starling_scroll(self.0.as_ptr(), x, y, delta_x, delta_y) })
    }

    pub fn pointer_move(&mut self, x: f64, y: f64) -> Result<(), String> {
        check(unsafe { starling_pointer_move(self.0.as_ptr(), x, y) })
    }

    /// Fails when no text control has focus.
    pub fn type_text(&mut self, text: &str) -> Result<(), String> {
        let text = c_string(text)?;
        check(unsafe { starling_type_text(self.0.as_ptr(), text.as_ptr()) })
    }

    /// `key` is a DOM key name such as `Enter`.
    pub fn press_key(&mut self, key: &str) -> Result<(), String> {
        let key = c_string(key)?;
        check(unsafe { starling_press_key(self.0.as_ptr(), key.as_ptr()) })
    }

    /// Paints into `pixels`, growing it when the engine reports a larger frame.
    pub fn render(&mut self, mut pixels: Vec<u8>) -> Result<Rgba, String> {
        loop {
            let (mut width, mut height) = (0i32, 0i32);
            let status = unsafe {
                starling_render(
                    self.0.as_ptr(),
                    pixels.as_mut_ptr(),
                    pixels.len(),
                    &mut width,
                    &mut height,
                )
            };
            let needed = width.max(0) as usize * height.max(0) as usize * 4;
            if status == 0 {
                pixels.truncate(needed);
                return Ok(Rgba {
                    width: width as u32,
                    height: height as u32,
                    pixels,
                });
            }
            if needed <= pixels.len() {
                return Err(last_error());
            }
            pixels.resize(needed, 0);
        }
    }
}

impl Drop for Session {
    fn drop(&mut self) {
        unsafe { starling_session_destroy(self.0.as_ptr()) }
    }
}

fn c_string(text: &str) -> Result<CString, String> {
    CString::new(text).map_err(|error| error.to_string())
}

fn check(status: i32) -> Result<(), String> {
    if status == 0 { Ok(()) } else { Err(last_error()) }
}

fn last_error() -> String {
    let text = unsafe { starling_last_error() };
    if text.is_null() {
        return "unknown Starling error".to_owned();
    }
    unsafe { CStr::from_ptr(text) }.to_string_lossy().into_owned()
}
