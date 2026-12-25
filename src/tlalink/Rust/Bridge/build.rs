fn main() {
    let root = std::path::PathBuf::from(std::env::var("CARGO_MANIFEST_DIR").unwrap())
        .join("..")
        .join("..")
        .join("..")
        .join("..");
    let path = root.join("native-toolchain.json");
    let pin: serde_json::Value = serde_json::from_slice(&std::fs::read(&path).unwrap()).unwrap();
    let version = pin["rust"]["analyzer_version"]
        .as_str()
        .expect("Missing analyzer version");
    println!("cargo:rustc-env=TLALINK_RUST_ANALYZER_VERSION={version}");
    println!("cargo:rerun-if-changed={}", path.display());
}
