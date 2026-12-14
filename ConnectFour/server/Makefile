CXX = g++
CXXFLAGS = -std=c++14 -Wall -Wextra -g -pthread

TARGET = server

SRCS = main.cpp GameEngine.cpp Protocol.cpp Player.cpp Room.cpp Server.cpp
OBJS = $(SRCS:.cpp=.o)

all: $(TARGET)

$(TARGET): $(OBJS)
	$(CXX) $(CXXFLAGS) -o $(TARGET) $(OBJS)

%.o: %.cpp
	$(CXX) $(CXXFLAGS) -c $< -o $@

clean:
	rm -f $(TARGET) $(OBJS)