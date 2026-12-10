use std::ffi::{CStr, CString};
use std::os::raw::c_char;
use std::panic;

use crate::serz::SerzReader;
use crate::vehicle::parse_vehicle_bytes;

#[repr(C)]
pub enum LsSerzStatus {
    Ok = 0,
    InvalidArgument = 1,
    IoError = 2,
    ParseError = 3,
    NotVehicle = 4,
    Panic = 5,
}

#[unsafe(no_mangle)]
pub extern "C" fn ls_serz_free_string(ptr: *mut c_char) {
    if !ptr.is_null() {
        unsafe {
            let _ = CString::from_raw(ptr);
        }
    }
}

fn set_out_json(out_json: *mut *mut c_char, json: String) {
    let cstr = CString::new(json).unwrap_or_default();
    unsafe {
        *out_json = cstr.into_raw();
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn ls_serz_parse_vehicle_bin(
    path: *const c_char,
    language: *const c_char,
    out_json: *mut *mut c_char,
) -> LsSerzStatus {
    let result = panic::catch_unwind(|| {
        if path.is_null() || out_json.is_null() {
            return LsSerzStatus::InvalidArgument;
        }
        let path_str = match unsafe { CStr::from_ptr(path) }.to_str() {
            Ok(s) => s,
            Err(_) => return LsSerzStatus::InvalidArgument,
        };
        let lang = if language.is_null() {
            ""
        } else {
            match unsafe { CStr::from_ptr(language) }.to_str() {
                Ok(s) => s,
                Err(_) => return LsSerzStatus::InvalidArgument,
            }
        };
        let bytes = match std::fs::read(path_str) {
            Ok(b) => b,
            Err(_) => return LsSerzStatus::IoError,
        };
        match parse_vehicle_bytes(&bytes, lang) {
            Ok(meta) => {
                let json = serde_json::to_string(&meta).unwrap_or_default();
                set_out_json(out_json, json);
                LsSerzStatus::Ok
            }
            Err(e) => {
                if e == "not a vehicle" || e == "not a vehicle blueprint" {
                    LsSerzStatus::NotVehicle
                } else {
                    LsSerzStatus::ParseError
                }
            }
        }
    });
    match result {
        Ok(s) => s,
        Err(_) => LsSerzStatus::Panic,
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn ls_serz_parse_vehicle_bytes(
    data: *const u8,
    len: usize,
    language: *const c_char,
    out_json: *mut *mut c_char,
) -> LsSerzStatus {
    let result = panic::catch_unwind(|| {
        if data.is_null() || out_json.is_null() {
            return LsSerzStatus::InvalidArgument;
        }
        let lang = if language.is_null() {
            ""
        } else {
            match unsafe { CStr::from_ptr(language) }.to_str() {
                Ok(s) => s,
                Err(_) => return LsSerzStatus::InvalidArgument,
            }
        };
        let slice = unsafe { std::slice::from_raw_parts(data, len) };
        match parse_vehicle_bytes(slice, lang) {
            Ok(meta) => {
                let json = serde_json::to_string(&meta).unwrap_or_default();
                set_out_json(out_json, json);
                LsSerzStatus::Ok
            }
            Err(e) => {
                if e == "not a vehicle" || e == "not a vehicle blueprint" {
                    LsSerzStatus::NotVehicle
                } else {
                    LsSerzStatus::ParseError
                }
            }
        }
    });
    match result {
        Ok(s) => s,
        Err(_) => LsSerzStatus::Panic,
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn ls_serz_parse_bin_to_xml(
    path: *const c_char,
    out_xml: *mut *mut c_char,
) -> LsSerzStatus {
    let result = panic::catch_unwind(|| {
        if path.is_null() || out_xml.is_null() {
            return LsSerzStatus::InvalidArgument;
        }
        let path_str = match unsafe { CStr::from_ptr(path) }.to_str() {
            Ok(s) => s,
            Err(_) => return LsSerzStatus::InvalidArgument,
        };
        let bytes = match std::fs::read(path_str) {
            Ok(b) => b,
            Err(_) => return LsSerzStatus::IoError,
        };
        let mut reader = SerzReader::new(&bytes);
        let node = match reader.parse() {
            Ok(n) => n,
            Err(_) => return LsSerzStatus::ParseError,
        };
        let xml = SerzReader::to_xml(&node, 0, true);
        set_out_json(out_xml, xml);
        LsSerzStatus::Ok
    });
    match result {
        Ok(s) => s,
        Err(_) => LsSerzStatus::Panic,
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn ls_serz_parse_bytes_to_xml(
    data: *const u8,
    len: usize,
    out_xml: *mut *mut c_char,
) -> LsSerzStatus {
    let result = panic::catch_unwind(|| {
        if data.is_null() || out_xml.is_null() {
            return LsSerzStatus::InvalidArgument;
        }
        let slice = unsafe { std::slice::from_raw_parts(data, len) };
        let mut reader = SerzReader::new(slice);
        let node = match reader.parse() {
            Ok(n) => n,
            Err(_) => return LsSerzStatus::ParseError,
        };
        let xml = SerzReader::to_xml(&node, 0, true);
        set_out_json(out_xml, xml);
        LsSerzStatus::Ok
    });
    match result {
        Ok(s) => s,
        Err(_) => LsSerzStatus::Panic,
    }
}
