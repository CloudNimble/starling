// SPDX-License-Identifier: Apache-2.0
use std::env;
use std::path::PathBuf;

fn main() {
    println!("cargo:rerun-if-env-changed=STARLING_LIB_DIR");
    let dir = env::var_os("STARLING_LIB_DIR")
        .map(PathBuf::from)
        .unwrap_or_else(|| PathBuf::from(env::var_os("CARGO_MANIFEST_DIR").unwrap()).join("lib"));
    let dir = dir.canonicalize().unwrap_or_else(|_| {
        panic!(
            "{} not found. Publish Starling.Native there first; see README.md.",
            dir.display()
        )
    });

    println!("cargo:rustc-link-search=native={}", dir.display());
    println!("cargo:rustc-link-lib=dylib=Starling.Native");
    // The library's install name is @rpath/libStarling.Native.dylib.
    println!("cargo:rustc-link-arg=-Wl,-rpath,{}", dir.display());
}
