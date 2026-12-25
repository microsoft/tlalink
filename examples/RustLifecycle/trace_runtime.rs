use std::collections::{BTreeSet, HashMap};
use std::fmt::Write;
use std::path::Path;
use std::sync::{Arc, Mutex};

#[derive(Clone)]
pub enum Value {
    Int(i32),
    Bool(bool),
    Text(String),
}

impl Value {
    fn json(&self) -> String {
        match self {
            Self::Int(value) => value.to_string(),
            Self::Bool(value) => value.to_string(),
            Self::Text(value) => quote(value),
        }
    }
}

struct Recorder {
    binding: String,
    events: Vec<String>,
    threads: HashMap<std::thread::ThreadId, usize>,
    last: HashMap<String, usize>,
    complete: bool,
}

#[derive(Clone)]
pub struct Trace {
    recorder: Arc<Mutex<Recorder>>,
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
            recorder: Arc::new(Mutex::new(Recorder {
                binding,
                events: Vec::new(),
                threads: HashMap::new(),
                last: HashMap::new(),
                complete: false,
            })),
        }
    }

    pub fn emit(&mut self, step: &str) {
        self.emit_event(
            "lifecycle",
            step,
            "commit",
            &Value::Int(1),
            &Value::Int(1),
            &[],
            &[],
        );
    }

    pub fn emit_event(
        &self,
        model: &str,
        step: &str,
        point: &str,
        actor: &Value,
        operation: &Value,
        arguments: &[Value],
        causes: &[usize],
    ) -> usize {
        self.emit_observed(
            model,
            step,
            point,
            actor,
            operation,
            arguments,
            causes,
            None,
            &[],
        )
    }

    pub fn emit_observed(
        &self,
        model: &str,
        step: &str,
        point: &str,
        actor: &Value,
        operation: &Value,
        arguments: &[Value],
        causes: &[usize],
        guard: Option<usize>,
        observations: &[(&str, Value)],
    ) -> usize {
        assert!(!matches!(actor, Value::Bool(_)) && !matches!(operation, Value::Bool(_)));
        assert!(matches!(
            point,
            "invoke" | "commit" | "complete" | "fault" | "cleanup"
        ));
        assert!(arguments.len() <= 8 && (observations.is_empty() || guard.is_some()));
        let mut recorder = self.recorder.lock().unwrap();
        assert!(!recorder.complete, "Trace already completed");
        let sequence = recorder.events.len() + 1;
        assert!(causes.iter().all(|id| *id > 0 && *id < sequence));
        let thread_id = std::thread::current().id();
        let next_thread = recorder.threads.len() + 1;
        let thread = *recorder.threads.entry(thread_id).or_insert(next_thread);
        let mut keys = vec![
            format!("operation:{model}:{}:{}", actor.json(), operation.json()),
            format!("thread:{thread}"),
        ];
        if let Some(guard) = guard {
            assert!(guard > 0);
            keys.push(format!("guard:{guard}"));
        }
        let mut predecessors: BTreeSet<usize> = causes.iter().copied().collect();
        for key in keys {
            if let Some(previous) = recorder.last.insert(key, sequence) {
                predecessors.insert(previous);
            }
        }
        let arguments = if arguments.is_empty() {
            String::new()
        } else {
            format!(
                ",\"arguments\":[{}]",
                arguments
                    .iter()
                    .map(Value::json)
                    .collect::<Vec<_>>()
                    .join(",")
            )
        };
        let observations = observations
            .iter()
            .map(|(id, value)| format!("{}:{}", quote(id), value.json()))
            .collect::<Vec<_>>()
            .join(",");
        let integers = |values: &[usize]| {
            values
                .iter()
                .map(usize::to_string)
                .collect::<Vec<_>>()
                .join(",")
        };
        recorder.events.push(format!(
            "{{\"sequence\":{sequence},\"model\":{},\"step\":{},\"point\":{},\"classification\":\"transition\",\
            \"connection\":1,\"actor\":{},\"operation\":{},\"observations\":{{{observations}}},\
            \"guard\":{},\"thread\":{thread},\"causes\":[{}],\"predecessors\":[{}]{arguments}}}",
            quote(model), quote(step), quote(point), actor.json(), operation.json(),
            guard.map(|id| id.to_string()).unwrap_or_else(|| "null".to_owned()),
            integers(causes), integers(&predecessors.into_iter().collect::<Vec<_>>())
        ));
        sequence
    }

    pub fn complete(self, path: &Path) -> std::io::Result<()> {
        let mut recorder = self.recorder.lock().unwrap();
        assert!(!recorder.complete, "Trace already completed");
        recorder.complete = true;
        let executable = std::env::current_exe()?;
        let executable = executable.to_str().ok_or_else(|| {
            std::io::Error::new(
                std::io::ErrorKind::InvalidData,
                "Non-Unicode executable path",
            )
        })?;
        std::fs::write(path, format!(
            "{{\"schema_version\":4,\"kind\":\"trace\",\"binding_id\":{},\"complete\":true,\
            \"event_count\":{},\"runtime\":\"rust\",\"os\":{},\"executable\":{},\"binaries\":{{}},\
            \"events\":[{}],\"boundary\":\"Manual typed Rust capture with explicit causal handoffs\"}}",
            quote(&recorder.binding), recorder.events.len(), quote(std::env::consts::OS),
            quote(executable), recorder.events.join(",")
        ))
    }
}
