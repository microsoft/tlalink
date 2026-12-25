pub mod arithmetic;

pub struct Counter {
    pub value: u32,
}

impl Counter {
    pub fn new() -> Self {
        Self { value: 0 }
    }

    pub fn add(&mut self, amount: u32) -> u32 {
        self.value = arithmetic::increment(self.value, amount);
        self.value
    }
}

pub trait Transform<T> {
    fn apply(&self, value: T) -> T;
}

impl Transform<u32> for Counter {
    fn apply(&self, value: u32) -> u32 {
        self.value + value
    }
}

pub fn generic_call<T: Transform<u32>>(handler: &T, value: u32) -> u32 {
    handler.apply(value)
}

pub fn run() -> u32 {
    let mut counter = Counter::new();
    counter.add(3)
}

pub async fn asynchronous(value: u32) -> u32 {
    arithmetic::async_increment(value).await
}

#[cfg(feature = "alternate")]
pub fn alternate() -> u32 {
    7
}
