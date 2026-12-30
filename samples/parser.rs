use std::collections::HashMap;

/// A tiny tokenizer.
#[derive(Debug, Clone, PartialEq)]
pub enum Token<'a> {
    Ident(&'a str),
    Number(f64),
    Symbol(char),
}

pub struct Lexer<'a> {
    input: &'a str,
    pos: usize,
}

impl<'a> Lexer<'a> {
    pub fn new(input: &'a str) -> Self {
        Self { input, pos: 0 }
    }

    pub fn next_token(&mut self) -> Option<Token<'a>> {
        let rest = &self.input[self.pos..];
        let c = rest.chars().next()?;
        self.pos += c.len_utf8();
        match c {
            '0'..='9' => Some(Token::Number(c.to_digit(10)? as f64)),
            _ if c.is_alphabetic() => Some(Token::Ident(&rest[..1])),
            other => Some(Token::Symbol(other)),
        }
    }
}

fn main() {
    let mut counts: HashMap<String, u32> = HashMap::new();
    let mut lexer = Lexer::new("a + 42");
    while let Some(token) = lexer.next_token() {
        *counts.entry(format!("{token:?}")).or_insert(0) += 1;
    }
    println!("{counts:#?}");
}
