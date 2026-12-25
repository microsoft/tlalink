use std::fmt::Write;
use std::path::Path;

pub struct Trace {
    binding: String,
    events: Vec<String>,
    owner: std::thread::ThreadId,
}

fn quote(value: &str) -> String {
    let mut result = String::from("\"");
    for ch in value.chars() {
        match ch {
            '"' => result.push_str("\\\""),
            '\\' => result.push_str("\\\\"),
            '\n' => result.push_str("\\n"),
            '\r' => result.push_str("\\r"),
            '\t' => result.push_str("\\t"),
            ch if ch < '\u{20}' => write!(result, "\\u{:04x}", ch as u32).unwrap(),
            ch => result.push(ch),
        }
    }
    result.push('"');
    result
}

impl Trace {
    pub fn new(binding: String) -> Self {
        Self {
            binding,
            events: Vec::new(),
            owner: std::thread::current().id(),
        }
    }

    pub fn emit(&mut self, step: &str) {
        assert_eq!(
            self.owner,
            std::thread::current().id(),
            "Only the creating thread may capture"
        );
        let previous = self.events.len();
        let predecessors = if previous == 0 {
            String::new()
        } else {
            previous.to_string()
        };
        self.events.push(format!(
            "{{\"sequence\":{},\"model\":\"lifecycle\",\"step\":{},\"point\":\"commit\",\
            \"classification\":\"transition\",\"connection\":1,\"actor\":1,\"operation\":1,\
            \"observations\":{{}},\"guard\":null,\"thread\":1,\"causes\":[],\"predecessors\":[{}]}}",
            previous + 1, quote(step), predecessors
        ));
    }

    pub fn complete(self, path: &Path) -> std::io::Result<()> {
        assert_eq!(
            self.owner,
            std::thread::current().id(),
            "Only the creating thread may complete"
        );
        let executable = std::env::current_exe()?;
        let executable = executable.to_str().ok_or_else(|| {
            std::io::Error::new(
                std::io::ErrorKind::InvalidData,
                "Non-Unicode executable path",
            )
        })?;
        let document = format!(
            "{{\"schema_version\":4,\"kind\":\"trace\",\"binding_id\":{},\"complete\":true,\
            \"event_count\":{},\"runtime\":\"rust\",\"os\":{},\"executable\":{},\"binaries\":{{}},\
            \"events\":[{}],\"boundary\":\"Manual single-thread Rust capture\"}}",
            quote(&self.binding),
            self.events.len(),
            quote(std::env::consts::OS),
            quote(executable),
            self.events.join(",")
        );
        std::fs::write(path, document)
    }
}
