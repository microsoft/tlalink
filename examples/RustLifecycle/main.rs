mod trace_runtime;

use trace_runtime::Trace;

struct Session {
    active: bool,
    finished: bool,
}

impl Session {
    fn acquire(&mut self, trace: &mut Trace) {
        assert!(!self.active && !self.finished);
        self.active = true;
        trace.emit("lifecycle::acquire");
    }

    fn release(&mut self, trace: &mut Trace) {
        assert!(self.active && !self.finished);
        self.active = false;
        trace.emit("lifecycle::release");
    }

    fn finish(&mut self, trace: &mut Trace) {
        self.finished = true;
        trace.emit("lifecycle::finish");
    }
}

fn main() -> Result<(), Box<dyn std::error::Error>> {
    let args: Vec<String> = std::env::args().collect();
    if !(args.len() == 3 || args.len() == 4 && args[3] == "--leak") {
        return Err("Expected trace path, binding identity and optional --leak".into());
    }
    let mut trace = Trace::new(args[2].clone());
    let mut session = Session {
        active: false,
        finished: false,
    };
    session.acquire(&mut trace);
    if args.len() == 3 {
        session.release(&mut trace);
    }
    session.finish(&mut trace);
    trace.complete(std::path::Path::new(&args[1]))?;
    Ok(())
}
