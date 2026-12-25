mod trace_runtime;

use std::sync::{Arc, Mutex};
use trace_runtime::{Trace, Value};

struct State {
    active: bool,
    closed: bool,
}

struct Gate {
    state: Mutex<State>,
    trace: Trace,
}

impl Gate {
    fn acquire(self: &Arc<Self>) -> Ticket {
        let mut state = self.state.lock().unwrap();
        assert!(!state.active && !state.closed);
        state.active = true;
        let event = self.trace.emit_observed(
            "gate",
            "gate::acquire",
            "commit",
            &Value::Int(1),
            &Value::Int(1),
            &[Value::Int(local_support::credit())],
            &[],
            Some(1),
            &[("gate::active", Value::Bool(state.active))],
        );
        Ticket {
            gate: self.clone(),
            event,
        }
    }

    fn release(&self, cause: usize) -> usize {
        let mut state = self.state.lock().unwrap();
        assert!(state.active);
        state.active = false;
        self.trace.emit_observed(
            "gate",
            "gate::release",
            "cleanup",
            &Value::Int(2),
            &Value::Int(2),
            &[],
            &[cause],
            Some(1),
            &[("gate::active", Value::Bool(state.active))],
        )
    }

    fn close(&self, cause: usize) {
        let mut state = self.state.lock().unwrap();
        state.closed = true;
        let causes = if cause == 0 { Vec::new() } else { vec![cause] };
        self.trace.emit_observed(
            "gate",
            "gate::close",
            "complete",
            &Value::Int(1),
            &Value::Int(1),
            &[],
            &causes,
            Some(1),
            &[("gate::active", Value::Bool(state.active))],
        );
    }
}

struct Ticket {
    gate: Arc<Gate>,
    event: usize,
}

impl Drop for Ticket {
    fn drop(&mut self) {
        self.gate.release(self.event);
    }
}

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let args: Vec<_> = std::env::args().collect();
    if !(args.len() == 3 || args.len() == 4 && matches!(args[3].as_str(), "--leak" | "--threaded"))
    {
        return Err("Expected trace path, binding ID and optional control".into());
    }
    let trace = Trace::new(args[2].clone());
    let gate = Arc::new(Gate {
        state: Mutex::new(State {
            active: false,
            closed: false,
        }),
        trace: trace.clone(),
    });
    let ticket = gate.acquire();
    if args.get(3).map(String::as_str) == Some("--leak") {
        std::mem::forget(ticket);
    } else if args.get(3).map(String::as_str) == Some("--threaded") {
        std::thread::spawn(move || drop(ticket)).join().unwrap();
    } else {
        drop(ticket);
    }
    gate.close(0);
    trace.complete(std::path::Path::new(&args[1]))?;
    Ok(())
}
