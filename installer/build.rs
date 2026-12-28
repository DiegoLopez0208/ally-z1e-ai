fn main() {
    println!("cargo:rerun-if-changed=../assets/icon.ico");
    winresource::WindowsResource::new()
        .set_icon_with_id("../assets/icon.ico", "1")
        .set("ProductName", "Ally Z1E AI")
        .set("FileDescription", "Ally Z1E AI installer")
        // Installs for the current user only: never ask for administrator rights.
        .set_manifest(r#"<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0">
<trustInfo xmlns="urn:schemas-microsoft-com:asm.v3"><security><requestedPrivileges>
<requestedExecutionLevel level="asInvoker" uiAccess="false"/>
</requestedPrivileges></security></trustInfo></assembly>"#)
        .compile()
        .unwrap();
}
